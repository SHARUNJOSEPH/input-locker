using System;
using System.Runtime.InteropServices;

namespace InputLocker.Core.Interop;

/// <summary>
/// SetupAPI P/Invoke surface used by <see cref="Engine.DeviceControl"/> to disable and
/// re-enable Plug-and-Play devices in-process (replacing the legacy app's
/// <c>Disable-PnpDevice</c> PowerShell helper).
/// </summary>
internal static class DeviceApi
{
    // ---- Device setup class GUIDs -----------------------------------------

    /// <summary><c>{4D36E96F-E325-11CE-BFC1-08002BE10318}</c> — "Mouse".</summary>
    public static readonly Guid GUID_DEVCLASS_MOUSE = new("4D36E96F-E325-11CE-BFC1-08002BE10318");

    /// <summary><c>{745A17A0-74D3-11D0-B6FE-00A0C90F57DA}</c> — "HIDClass".</summary>
    public static readonly Guid GUID_DEVCLASS_HIDCLASS = new("745A17A0-74D3-11D0-B6FE-00A0C90F57DA");

    /// <summary><c>{4D36E96B-E325-11CE-BFC1-08002BE10318}</c> — "Keyboard".</summary>
    public static readonly Guid GUID_DEVCLASS_KEYBOARD = new("4D36E96B-E325-11CE-BFC1-08002BE10318");

    // ---- SetupDi flags and property keys ----------------------------------

    /// <summary>Only return devices that are currently present.</summary>
    public const uint DIGCF_PRESENT = 0x00000002;

    /// <summary><c>SPDRP_DEVICEDESC</c> — the device description string.</summary>
    public const uint SPDRP_DEVICEDESC = 0x00000000;

    /// <summary><c>SPDRP_FRIENDLYNAME</c> — the user-visible device name.</summary>
    public const uint SPDRP_FRIENDLYNAME = 0x0000000C;

    // ---- Class-installer function codes and state-change values -----------

    /// <summary><c>DIF_PROPERTYCHANGE</c> — change a device's enable/disable state.</summary>
    public const int DIF_PROPERTYCHANGE = 0x00000012;

    /// <summary><c>DICS_ENABLE</c> — enable the device.</summary>
    public const uint DICS_ENABLE = 0x00000001;

    /// <summary><c>DICS_DISABLE</c> — disable the device.</summary>
    public const uint DICS_DISABLE = 0x00000002;

    /// <summary><c>DICS_FLAG_GLOBAL</c> — change applies on all hardware profiles.</summary>
    public const uint DICS_FLAG_GLOBAL = 0x00000001;

    /// <summary><c>DICS_FLAG_CONFIGSPECIFIC</c> — change applies to the current profile.</summary>
    public const uint DICS_FLAG_CONFIGSPECIFIC = 0x00000002;

    // ---- Win32 error codes ------------------------------------------------

    public const int ERROR_NO_MORE_ITEMS = 259;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;

    // ---- Structs ----------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_CLASSINSTALL_HEADER
    {
        public uint cbSize;
        public uint InstallFunction;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_PROPCHANGE_PARAMS
    {
        public SP_CLASSINSTALL_HEADER ClassInstallHeader;
        public uint StateChange;
        public uint Scope;
        public uint HwProfile;
    }

    // ---- SetupAPI ---------------------------------------------------------

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInfo", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiEnumDeviceInfo(
        IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiGetDeviceRegistryProperty(
        IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, uint property,
        out uint propertyRegDataType, [Out] byte[]? propertyBuffer, uint propertyBufferSize,
        out uint requiredSize);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiGetDeviceInstanceId(
        IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        [Out] char[]? deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiSetClassInstallParamsW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiSetClassInstallParams(
        IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        ref SP_PROPCHANGE_PARAMS classInstallParams, uint classInstallParamsSize);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiCallClassInstaller", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiCallClassInstaller(
        int installFunction, IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiDestroyDeviceInfoList", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
}
