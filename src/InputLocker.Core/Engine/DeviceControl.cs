using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using InputLocker.Core.Interop;

namespace InputLocker.Core.Engine;

/// <summary>
/// In-process SetupAPI implementation of <see cref="IDeviceControl"/>: it disables the
/// Precision Touchpad (PTP) / digitizer devices and re-enables exactly the set it disabled.
/// </summary>
/// <remarks>
/// <para>
/// This replaces the legacy app's elevated <c>Disable-PnpDevice</c> PowerShell helper; no
/// subprocess is started. It requires administrator rights, guaranteed by the app manifest
/// (<c>requireAdministrator</c>).
/// </para>
/// <para>
/// Candidates are enumerated over the <c>Mouse</c>, <c>HIDClass</c> and <c>Keyboard</c>
/// setup classes (matching the legacy <c>_TOUCHPAD_CLASSES</c>) and filtered by friendly
/// name with the regexes ported from <c>touchpad_guard.py</c>. A disabled PnP device stays
/// present, so the same enumeration finds it again when re-enabling.
/// </para>
/// </remarks>
public sealed class DeviceControl : IDeviceControl
{
    // Ported verbatim from src/input_locker/overlay/touchpad_guard.py (_TOUCHPAD_MATCH).
    private const string TouchpadPattern =
        @"touch ?pad|track ?pad|synaptics|elan|alps|goodix|precision.?touch|hid.?compliant.?touch|hid.?digitizer";

    // Ported verbatim from touchpad_guard.py (_TOUCHSCREEN_MATCH). Exclusions win.
    private const string TouchscreenPattern =
        @"touch ?screen|touch.?display|pen.?digitizer|stylus";

    private static readonly Regex CandidateRegex = new(
        TouchpadPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ExclusionRegex = new(
        TouchscreenPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // The setup classes scanned for PTP devices (legacy _TOUCHPAD_CLASSES).
    private static readonly Guid[] CandidateClasses =
    {
        DeviceApi.GUID_DEVCLASS_MOUSE,
        DeviceApi.GUID_DEVCLASS_HIDCLASS,
        DeviceApi.GUID_DEVCLASS_KEYBOARD,
    };

    private static readonly IntPtr InvalidHandleValue = new(-1);

    private readonly Func<IEnumerable<string>> _enumerateTouchpadIds;

    /// <summary>
    /// Creates a device control that finds candidates through
    /// <paramref name="enumerateTouchpadIds"/>. The delegate returns the instance IDs of the
    /// touchpads to disable; production supplies the SetupAPI enumeration (see
    /// <see cref="Create"/>), tests can inject a fixed list.
    /// </summary>
    public DeviceControl(Func<IEnumerable<string>> enumerateTouchpadIds)
    {
        _enumerateTouchpadIds = enumerateTouchpadIds
            ?? throw new ArgumentNullException(nameof(enumerateTouchpadIds));
    }

    /// <summary>Creates the production instance backed by live SetupAPI enumeration.</summary>
    public static DeviceControl Create() => new(EnumerateTouchpadIds);

    /// <summary>
    /// True when <paramref name="friendlyName"/> names a touchpad / PTP digitizer device: it
    /// matches the legacy touchpad pattern and does not match the touchscreen/stylus exclusion.
    /// </summary>
    internal static bool IsTouchpadCandidate(string? friendlyName)
    {
        if (string.IsNullOrEmpty(friendlyName))
            return false;

        if (ExclusionRegex.IsMatch(friendlyName))
            return false;

        return CandidateRegex.IsMatch(friendlyName);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> DisableTouchpads()
    {
        var disabled = new List<string>();

        IEnumerable<string> candidates;
        try
        {
            candidates = _enumerateTouchpadIds() ?? Array.Empty<string>();
        }
        catch (Exception ex)
        {
            Log($"device enumeration failed: {ex.Message}");
            return disabled;
        }

        foreach (string instanceId in Distinct(candidates))
        {
            if (ChangeDeviceState(instanceId, enable: false))
                disabled.Add(instanceId);
        }

        return disabled;
    }

    /// <inheritdoc />
    public void Enable(IReadOnlyList<string> instanceIds)
    {
        if (instanceIds is null)
            return;

        foreach (string instanceId in Distinct(instanceIds))
        {
            // Best-effort: a single missing device must not block re-enabling the rest.
            ChangeDeviceState(instanceId, enable: true);
        }
    }

    /// <summary>
    /// Finds a present device by instance ID and applies <c>DICS_DISABLE</c> /
    /// <c>DICS_ENABLE</c> through <c>DIF_PROPERTYCHANGE</c>. Returns true on success, logging
    /// and returning false otherwise.
    /// </summary>
    private static bool ChangeDeviceState(string instanceId, bool enable)
    {
        if (string.IsNullOrEmpty(instanceId))
            return false;

        foreach (Guid candidateClass in CandidateClasses)
        {
            Guid classGuid = candidateClass;
            IntPtr set = DeviceApi.SetupDiGetClassDevs(
                ref classGuid, null, IntPtr.Zero, DeviceApi.DIGCF_PRESENT);
            if (set == InvalidHandleValue)
                continue;

            try
            {
                var info = new DeviceApi.SP_DEVINFO_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<DeviceApi.SP_DEVINFO_DATA>(),
                };

                for (uint index = 0; DeviceApi.SetupDiEnumDeviceInfo(set, index, ref info); index++)
                {
                    string? foundId = ReadInstanceId(set, ref info);
                    if (!string.Equals(foundId, instanceId, StringComparison.OrdinalIgnoreCase))
                        continue;

                    return ApplyStateChange(set, ref info, enable, instanceId);
                }
            }
            finally
            {
                DeviceApi.SetupDiDestroyDeviceInfoList(set);
            }
        }

        Log($"device '{instanceId}' not found among present devices; skipping {(enable ? "enable" : "disable")}");
        return false;
    }

    private static bool ApplyStateChange(
        IntPtr set, ref DeviceApi.SP_DEVINFO_DATA info, bool enable, string instanceId)
    {
        var parameters = new DeviceApi.SP_PROPCHANGE_PARAMS
        {
            ClassInstallHeader = new DeviceApi.SP_CLASSINSTALL_HEADER
            {
                cbSize = (uint)Marshal.SizeOf<DeviceApi.SP_CLASSINSTALL_HEADER>(),
                InstallFunction = DeviceApi.DIF_PROPERTYCHANGE,
            },
            StateChange = enable ? DeviceApi.DICS_ENABLE : DeviceApi.DICS_DISABLE,
            Scope = DeviceApi.DICS_FLAG_GLOBAL,
            HwProfile = 0,
        };

        uint size = (uint)Marshal.SizeOf<DeviceApi.SP_PROPCHANGE_PARAMS>();
        if (!DeviceApi.SetupDiSetClassInstallParams(set, ref info, ref parameters, size))
        {
            Log($"SetupDiSetClassInstallParams failed for '{instanceId}' (error {Marshal.GetLastWin32Error()})");
            return false;
        }

        if (!DeviceApi.SetupDiCallClassInstaller(DeviceApi.DIF_PROPERTYCHANGE, set, ref info))
        {
            Log($"SetupDiCallClassInstaller(DIF_PROPERTYCHANGE) failed for '{instanceId}' (error {Marshal.GetLastWin32Error()})");
            return false;
        }

        Log($"device '{instanceId}' {(enable ? "enabled" : "disabled")}");
        return true;
    }

    // ---- Enumeration -------------------------------------------------------

    /// <summary>Default enumerator: present devices in the candidate classes that pass the filter.</summary>
    private static IEnumerable<string> EnumerateTouchpadIds()
    {
        var ids = new List<string>();

        foreach (Guid candidateClass in CandidateClasses)
        {
            Guid classGuid = candidateClass;
            IntPtr set = DeviceApi.SetupDiGetClassDevs(
                ref classGuid, null, IntPtr.Zero, DeviceApi.DIGCF_PRESENT);
            if (set == InvalidHandleValue)
                continue;

            try
            {
                var info = new DeviceApi.SP_DEVINFO_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<DeviceApi.SP_DEVINFO_DATA>(),
                };

                for (uint index = 0; DeviceApi.SetupDiEnumDeviceInfo(set, index, ref info); index++)
                {
                    string? friendlyName = ReadFriendlyName(set, ref info);
                    if (!IsTouchpadCandidate(friendlyName))
                        continue;

                    string? instanceId = ReadInstanceId(set, ref info);
                    if (string.IsNullOrEmpty(instanceId))
                        continue;

                    Log($"touchpad candidate: name='{friendlyName}' id='{instanceId}'");
                    ids.Add(instanceId);
                }
            }
            finally
            {
                DeviceApi.SetupDiDestroyDeviceInfoList(set);
            }
        }

        return ids;
    }

    private static string? ReadFriendlyName(IntPtr set, ref DeviceApi.SP_DEVINFO_DATA info)
    {
        string? name = ReadRegistryString(set, ref info, DeviceApi.SPDRP_FRIENDLYNAME);
        return name ?? ReadRegistryString(set, ref info, DeviceApi.SPDRP_DEVICEDESC);
    }

    private static string? ReadRegistryString(IntPtr set, ref DeviceApi.SP_DEVINFO_DATA info, uint property)
    {
        var buffer = new byte[2048];
        if (!DeviceApi.SetupDiGetDeviceRegistryProperty(
                set, ref info, property, out _, buffer, (uint)buffer.Length, out uint required))
        {
            return null;
        }

        // The setup API returns a UTF-16 (REG_SZ) string including its terminator.
        int byteCount = (int)Math.Min(required, (uint)buffer.Length);
        if (byteCount <= 0)
            return null;

        string value = Encoding.Unicode.GetString(buffer, 0, byteCount).TrimEnd('\0');
        return value.Length == 0 ? null : value;
    }

    private static string? ReadInstanceId(IntPtr set, ref DeviceApi.SP_DEVINFO_DATA info)
    {
        var buffer = new char[1024];
        if (!DeviceApi.SetupDiGetDeviceInstanceId(
                set, ref info, buffer, (uint)buffer.Length, out uint required))
        {
            if (Marshal.GetLastWin32Error() != DeviceApi.ERROR_INSUFFICIENT_BUFFER)
                return null;

            buffer = new char[required];
            if (!DeviceApi.SetupDiGetDeviceInstanceId(
                    set, ref info, buffer, (uint)buffer.Length, out _))
            {
                return null;
            }
        }

        string value = new string(buffer).TrimEnd('\0');
        return value.Length == 0 ? null : value;
    }

    private static IEnumerable<string> Distinct(IEnumerable<string> values)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string value in values)
        {
            if (!string.IsNullOrEmpty(value) && seen.Add(value))
                yield return value;
        }
    }

    private static void Log(string message) => Trace.WriteLine($"[DeviceControl] {message}");
}
