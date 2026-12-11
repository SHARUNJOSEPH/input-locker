# Input Locker v1 Rebuild Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship a single elevated Windows desktop executable that swallows global keyboard/mouse input behind a non-activating overlay, with no console window and no PowerShell helper processes.

**Architecture:** Three-project .NET 8 solution. `InputLocker.Core` holds all engine logic behind plain interfaces (testable without a UI). `InputLocker.App` is a WPF `WinExe` with an elevated manifest hosting the tray icon, overlay, settings, and password dialog. `InputLocker.Core.Tests` is xUnit. Engine logic is ported from the existing `dotnet/InputLocker` prototype and the tested semantics of the Python `src/input_locker` tree.

**Tech Stack:** C# 12, .NET 8 (`net8.0-windows`), WPF, WinForms `NotifyIcon` (for tray only), Win32 P/Invoke, SetupAPI/CfgMgr32, xUnit 2.9, `System.Text.Json`.

**Spec:** `docs/superpowers/specs/2026-12-11-input-locker-v1-rebuild-design.md`

## Global Constraints

- Target framework: `net8.0-windows`, `Nullable=enable`, `ImplicitUsings=enable`.
- App project `OutputType=WinExe` (structural no-console guarantee — never change this).
- App manifest: `requestedExecutionLevel level="requireAdministrator" uiAccess="false"`.
- No `Process.Start`, no `.ps1`, no `schtasks`, no subprocesses anywhere in shipped code.
- Password: PBKDF2-HMAC-SHA256, 100,000 iterations, 16-byte random salt, constant-time compare. Plaintext never written to disk.
- Overlay HWND styles: `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_TOPMOST`; show with `SWP_NOACTIVATE`; `WM_MOUSEACTIVATE` → `MA_NOACTIVATEANDEAT`.
- Config path: `%APPDATA%\InputLocker\settings.json`.
- Single-instance mutex name: `Global\InputLocker.SingleInstance`.
- New code lives under `src/InputLocker.*` and `tests/InputLocker.Core.Tests`; the existing Python tree and `dotnet/InputLocker` prototype are not modified except where a task explicitly says so.

## Review Focus

- **Hook thread lifetime:** if the STA message-loop thread that owns the low-level hooks exits or blocks, the OS silently removes the hooks and input is no longer swallowed while the UI still says "locked". Expect: lock state and hook installation never diverge.
- **Restore-on-crash:** a killed or crashed elevated process must not leave the cursor clipped, the touchpad disabled, or a full-screen topmost window stranded. Expect: cursor and devices restored on unlock, on explicit Recover, and on unhandled exception.
- **Hotkey during overlay:** the unlock combo must be recognized inside the hook filter (not by a UI-level key handler) while every other key is swallowed. Expect: unlock works while locked; nothing else does.
- **Wrong password:** an incorrect password must not transition state, must not dismiss the overlay, and must remain retryable. Expect: overlay stays, a second attempt still verifies.
- **Second instance while locked:** launching the exe again must not install a second pair of hooks or unclip the cursor. Expect: the second process exits and the first keeps its state.

---

## File Structure

```
InputLocker.sln
src/
  InputLocker.Core/
    InputLocker.Core.csproj
    Interop/NativeMethods.cs          Win32 P/Invoke surface
    Interop/DeviceApi.cs              SetupAPI + CfgMgr32 P/Invoke
    Hooks/HotkeyBinding.cs            hotkey parse/match
    Hooks/HookService.cs              WH_KEYBOARD_LL/WH_MOUSE_LL thread
    Engine/LockerState.cs             4-state enum
    Engine/LockerEngine.cs            FSM + orchestration
    Engine/IDeviceControl.cs          interface
    Engine/DeviceControl.cs           real SetupAPI implementation
    Engine/ICursorGuard.cs            interface
    Engine/CursorGuard.cs             real ClipCursor implementation
    Settings/AppSettings.cs           settings record
    Settings/SettingsStore.cs         JSON load/save
    Settings/PasswordHasher.cs        PBKDF2
    Settings/AutostartService.cs      HKCU Run key
  InputLocker.App/
    InputLocker.App.csproj
    app.manifest
    App.xaml / App.xaml.cs
    SingleInstance.cs
    Overlay/OverlayWindow.xaml(.cs)
    UI/TrayIcon.cs
    UI/SettingsWindow.xaml(.cs)
    UI/PasswordDialog.xaml(.cs)
    Assets/app.ico                  (copied from existing assets/app_icon.ico)
tests/
  InputLocker.Core.Tests/
    InputLocker.Core.Tests.csproj
    HotkeyBindingTests.cs
    LockerEngineTests.cs
    PasswordHasherTests.cs
    SettingsStoreTests.cs
build.ps1
```

Each task below creates its files and its tests; later tasks consume the exact
signatures given in each Interfaces block.

---

### Task 1: Solution and project scaffolding

**Files:**
- Create: `InputLocker.sln`
- Create: `src/InputLocker.Core/InputLocker.Core.csproj`
- Create: `src/InputLocker.App/InputLocker.App.csproj`
- Create: `src/InputLocker.App/app.manifest`
- Create: `tests/InputLocker.Core.Tests/InputLocker.Core.Tests.csproj`
- Create: `src/InputLocker.Core/Placeholder.cs`, `src/InputLocker.App/App.xaml`, `src/InputLocker.App/App.xaml.cs` (minimal, compiles)

**Interfaces:**
- Consumes: nothing.
- Produces: a solution that builds with `dotnet build InputLocker.sln`; project names/namespaces `InputLocker.Core`, `InputLocker.App`, `InputLocker.Core.Tests`.

- [ ] **Step 1: Create the three csproj files and the manifest**

`InputLocker.Core.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
  </PropertyGroup>
</Project>
```

`InputLocker.App.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <UseWPF>true</UseWPF>
    <UseWindowsForms>true</UseWindowsForms>
    <ApplicationManifest>app.manifest</ApplicationManifest>
    <AssemblyName>InputLocker</AssemblyName>
    <RootNamespace>InputLocker.App</RootNamespace>
    <Version>1.0.0</Version>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\InputLocker.Core\InputLocker.Core.csproj" />
  </ItemGroup>
</Project>
```

`app.manifest`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2">
    <security>
      <requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3">
        <requestedExecutionLevel level="requireAdministrator" uiAccess="false" />
      </requestedPrivileges>
    </security>
  </trustInfo>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
    <application>
      <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}" />
      <supportedOS Id="{1f676c76-80e1-4239-95bb-83d0f6d0da78}" />
    </application>
  </compatibility>
</assembly>
```

`InputLocker.Core.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.10.0" />
    <PackageReference Include="xunit" Version="2.9.0" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
  </ItemGroup>
  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\src\InputLocker.Core\InputLocker.Core.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 2: Add minimal App entry point and a Core placeholder type**

`App.xaml`:

```xml
<Application x:Class="InputLocker.App.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
</Application>
```

`App.xaml.cs`:

```csharp
namespace InputLocker.App;

public partial class App : System.Windows.Application
{
}
```

`Placeholder.cs` in Core: `namespace InputLocker.Core; internal static class Placeholder { }`

- [ ] **Step 3: Create the solution and add projects**

Run:
```powershell
dotnet new sln -n InputLocker
dotnet sln add src/InputLocker.Core/InputLocker.Core.csproj src/InputLocker.App/InputLocker.App.csproj tests/InputLocker.Core.Tests/InputLocker.Core.Tests.csproj
```

- [ ] **Step 4: Build to verify it compiles**

Run: `dotnet build InputLocker.sln`
Expected: `Build succeeded` with 0 errors.

- [ ] **Step 5: Run the empty test project**

Run: `dotnet test tests/InputLocker.Core.Tests`
Expected: exits 0, no tests found or 0 passed.

- [ ] **Step 6: Commit**

```bash
git add InputLocker.sln src/InputLocker.Core src/InputLocker.App tests/InputLocker.Core.Tests
git commit -m "build: scaffold three-project .NET 8 solution for v1 rebuild"
```

---

### Task 2: HotkeyBinding (parse + match)

**Files:**
- Create: `src/InputLocker.Core/Hooks/HotkeyBinding.cs`
- Test: `tests/InputLocker.Core.Tests/HotkeyBindingTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `public readonly record struct HotkeyBinding(int Vk, bool Ctrl, bool Alt, bool Shift, bool Win, string Raw)`
  - `public static HotkeyBinding Parse(string text)` — throws `FormatException` on invalid input.
  - `public static bool TryParse(string text, out HotkeyBinding binding)`
  - `public bool Matches(int triggerVk, IReadOnlySet<int> activeKeys)`
  - `public bool ModifiersOnly { get; }`
  - `public override string ToString()` → canonical `"Ctrl+Alt+Shift+U"` form.

All virtual-key constants (`VK_CONTROL=0x11`, `VK_LCONTROL=0xA2`, `VK_RCONTROL=0xA3`, `VK_SHIFT=0x10`, `VK_LSHIFT=0xA0`, `VK_RSHIFT=0xA1`, `VK_MENU=0x12`, `VK_LMENU=0xA4`, `VK_RMENU=0xA5`, `VK_LWIN=0x5B`, `VK_RWIN=0x5C`) and the keyboard message constants `WM_KEYDOWN=0x0100`, `WM_KEYUP=0x0101`, `WM_SYSKEYDOWN=0x0104`, `WM_SYSKEYUP=0x0105` are declared as `public const int` inside `HotkeyBinding`. `HookService` (Task 4) reads them from there; `NativeMethods` (Task 3) does not need to redeclare them.

- [ ] **Step 1: Write the failing tests**

```csharp
using InputLocker.Core.Hooks;

public class HotkeyBindingTests
{
    [Fact]
    public void Parse_SingleFunctionKey()
    {
        var b = HotkeyBinding.Parse("F11");
        Assert.Equal(0x7A, b.Vk);
        Assert.False(b.Ctrl);
        Assert.False(b.ModifiersOnly);
        Assert.Equal("F11", b.ToString());
    }

    [Fact]
    public void Parse_ComboWithModifiers()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift+U");
        Assert.Equal(0x55, b.Vk);
        Assert.True(b.Ctrl);
        Assert.True(b.Alt);
        Assert.True(b.Shift);
        Assert.False(b.Win);
    }

    [Fact]
    public void Parse_ModifiersOnly()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift");
        Assert.Equal(0, b.Vk);
        Assert.True(b.ModifiersOnly);
    }

    [Theory]
    [InlineData("")]
    [InlineData("F99")]
    [InlineData("Ctrl+")]
    [InlineData("Banana")]
    public void Parse_Invalid_Throws(string text)
    {
        Assert.Throws<FormatException>(() => HotkeyBinding.Parse(text));
    }

    [Fact]
    public void Matches_OrderIndependent()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift+U");
        var keys = new HashSet<int> { 0xA2, 0xA4, 0xA0, 0x55 };
        Assert.True(b.Matches(0x55, keys));
        // Trigger on a modifier whose partners are all held
        Assert.True(b.Matches(0xA2, keys));
    }

    [Fact]
    public void Matches_RejectsMissingModifier()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift+U");
        var keys = new HashSet<int> { 0xA2, 0xA4, 0x55 }; // no Shift
        Assert.False(b.Matches(0x55, keys));
    }

    [Fact]
    public void Matches_RejectsExtraModifier()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift+U");
        var keys = new HashSet<int> { 0xA2, 0xA4, 0xA0, 0x5B, 0x55 }; // Win too
        Assert.False(b.Matches(0x55, keys));
    }

    [Fact]
    public void Matches_ModifiersOnly_FiresWhenAllHeld()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift");
        var keys = new HashSet<int> { 0xA2, 0xA4, 0xA0 };
        Assert.True(b.Matches(0xA0, keys));
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/InputLocker.Core.Tests --filter HotkeyBindingTests`
Expected: FAIL, `HotkeyBinding` not found.

- [ ] **Step 3: Implement `HotkeyBinding`**

Port the named-key table and modifier sets from `src/input_locker/hooks/hotkey.py` (Backspace, Tab, Enter, Pause, CapsLock, Escape, Space, PageUp/PageDown/End/Home/Arrows, PrintScreen, Insert, Delete, ScrollLock, F1–F24, 0–9, A–Z). `Parse` splits on `+`, treats `Ctrl`/`Control`, `Alt`, `Shift`, `Win` as modifiers, and the final token as the base key; a base token that is itself a modifier makes it modifiers-only (`Vk = 0`). `Matches` builds the combo key set exactly as the Python version then requires the currently-held modifiers to equal the binding's flags. `ToString` emits modifiers in `Ctrl+Alt+Shift+Win` order then the base key name.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/InputLocker.Core.Tests --filter HotkeyBindingTests`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add src/InputLocker.Core/Hooks/HotkeyBinding.cs tests/InputLocker.Core.Tests/HotkeyBindingTests.cs
git commit -m "feat(core): add hotkey parsing and matching"
```

---

### Task 3: NativeMethods P/Invoke surface

**Files:**
- Create: `src/InputLocker.Core/Interop/NativeMethods.cs`

**Interfaces:**
- Consumes: nothing.
- Produces (all `internal static` in `InputLocker.Core.Interop`):
  - Hook structs `KBDLLHOOKSTRUCT`, `MSLLHOOKSTRUCT`, `POINT`.
  - `delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);`
  - `SetWindowsHookEx`, `UnhookWindowsHookEx`, `CallNextHookEx`, `GetModuleHandle`.
  - `ClipCursor`, `ShowCursor`, `GetCursorPos`, `SetCursorPos`.
  - `GetSystemMetrics` with `SM_XVIRTUALSCREEN=76 … SM_CYVIRTUALSCREEN=79`.
  - `GetWindowLongPtr`/`SetWindowLongPtr` (via `GetWindowLong`/`SetWindowLong` on x86 fallback), `SetWindowPos`, `GetForegroundWindow`.
  - `GetMessage`, `TranslateMessage`, `DispatchMessage`, `PostThreadMessage`, `GetCurrentThreadId`.
  - Constants: `WH_KEYBOARD_LL=13`, `WH_MOUSE_LL=14`, `WM_KEYDOWN/UP`, `WM_SYSKEYDOWN/UP`, mouse messages, `GWL_EXSTYLE=-20`, `WS_EX_*`, `SWP_*`, `HWND_TOPMOST`, `WM_MOUSEACTIVATE=0x21`, `MA_NOACTIVATEANDEAT=3`, `WM_DISPLAYCHANGE=0x7E`.

- [ ] **Step 1: Write `NativeMethods.cs`**

Declare the `LIBRARY_IMPORT` calls above with `SetLastError=true` where appropriate. This is a pure declaration file and has no unit tests; it is verified by the code that uses it in Tasks 4 and 9.

- [ ] **Step 2: Build**

Run: `dotnet build src/InputLocker.Core`
Expected: 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/InputLocker.Core/Interop/NativeMethods.cs src/InputLocker.Core/Hooks/HotkeyBinding.cs
git commit -m "feat(core): add Win32 P/Invoke declarations"
```

---

### Task 4: HookService (low-level hooks on a message thread)

**Files:**
- Create: `src/InputLocker.Core/Hooks/HookService.cs`
- Test: `tests/InputLocker.Core.Tests/HookServiceTests.cs`

**Interfaces:**
- Consumes: `NativeMethods` (Task 3), `HotkeyBinding` (Task 2).
- Produces:
  - `public sealed class HookService : IDisposable`
  - `public bool IsSwallowing { get; set; }` (volatile)
  - `public HotkeyBinding LockHotkey { get; set; }`
  - `public HotkeyBinding UnlockHotkey { get; set; }`
  - `public event Action? LockHotkeyPressed;`
  - `public event Action? UnlockHotkeyPressed;`
  - `public void Install()` — starts the STA thread and installs both hooks; throws `Win32Exception` on failure.
  - `public void Uninstall()`.
  - Callbacks are raised from the hook thread; the App marshals to the dispatcher.

- [ ] **Step 1: Write the failing test (hook thread lifecycle, no swallowing assertion yet)**

```csharp
using InputLocker.Core.Hooks;

public class HookServiceTests
{
    [Fact]
    public void Install_StartsThread_And_Uninstall_Stops_It()
    {
        using var svc = new HookService();
        svc.Install();
        Assert.True(svc.IsInstalled);
        svc.Uninstall();
        Assert.False(svc.IsInstalled);
    }

    [Fact]
    public void Install_Is_Idempotent()
    {
        using var svc = new HookService();
        svc.Install();
        svc.Install(); // must not throw or install twice
        Assert.True(svc.IsInstalled);
    }
}
```

Add `public bool IsInstalled { get; }` to the Produces list.

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/InputLocker.Core.Tests --filter HookServiceTests`
Expected: FAIL, type not found.

- [ ] **Step 3: Implement `HookService`**

Create a dedicated `Thread` with `SetApartmentState(ApartmentState.STA)`. In the thread body: `GetModuleHandle(null)`, `SetWindowsHookEx(WH_KEYBOARD_LL, …)` and `SetWindowsHookEx(WH_MOUSE_LL, …)`, then a `GetMessage` loop. The keyboard callback: read `KBDLLHOOKSTRUCT.vkCode`; only on `WM_KEYDOWN`/`WM_SYSKEYDOWN` update a `HashSet<int>` of active keys (and on key-up remove). If `UnlockHotkey.Matches(vk, activeKeys)` raise `UnlockHotkeyPressed`; else if `IsSwallowing` raise nothing and return `(IntPtr)1` to swallow; if `IsSwallowing` return `(IntPtr)1`; otherwise `CallNextHookEx`. The grab of the `LockHotkey` check must also work when not locked (it is what enables F11 to lock). Custom key up handling must not swallow the unlock key-up or the OS sees a stuck modifier. Store `_messageThreadId` from `GetCurrentThreadId()` and post `WM_QUIT` to it in `Uninstall()`.

- [ ] **Step 4: Run tests**

Run: `dotnet test tests/InputLocker.Core.Tests --filter HookServiceTests`
Expected: pass.

- [ ] **Step 5: Commit**

```bash
git add src/InputLocker.Core/Hooks/HookService.cs tests/InputLocker.Core.Tests/HookServiceTests.cs
git commit -m "feat(core): add low-level hook service on dedicated message thread"
```

---

### Task 5: LockerEngine FSM + CursorGuard + IDeviceControl

**Files:**
- Create: `src/InputLocker.Core/Engine/LockerState.cs`
- Create: `src/InputLocker.Core/Engine/LockerEngine.cs`
- Create: `src/InputLocker.Core/Engine/ICursorGuard.cs`
- Create: `src/InputLocker.Core/Engine/CursorGuard.cs`
- Create: `src/InputLocker.Core/Engine/IDeviceControl.cs`
- Test: `tests/InputLocker.Core.Tests/LockerEngineTests.cs`

**Interfaces:**
- Consumes: `HookService` (Task 4) — but only by interface `IHookSink` to keep the FSM testable; define `public interface IHookSink { bool IsSwallowing { get; set; } }` and have `HookService` implement it (adjust Task 4 file to implement the interface).
- Produces:
  - `public enum LockerState { Unlocked, Locking, Locked, Unlocking }`
  - `public interface ICursorGuard { void Confine(); void Release(); }`
  - `public interface IDeviceControl { IReadOnlyList<string> DisableTouchpads(); void Enable(IReadOnlyList<string> instanceIds); }`
  - `public sealed class LockerEngine`
    - ctor `LockerEngine(IHookSink hooks, ICursorGuard cursor, IDeviceControl devices)`
    - `public LockerState State { get; }`
    - `public bool IsLocked { get; }`
    - `public event Action<LockerState, LockerState>? StateChanged`
    - `public void Lock()` — idempotent; `Unlocked→Locking→Locked`; calls `cursor.Confine()` and `devices.DisableTouchpads()` while in `Locking`; sets `hooks.IsSwallowing=true`.
    - `public void Unlock()` — idempotent; `Locked→Unlocking→Unlocked`; sets `hooks.IsSwallowing=false`, `devices.Enable(saved)`, `cursor.Release()`.
    - `public void ForceReset()` — from any state to `Unlocked`, always invoking the same restore calls (safe if already released).

- [ ] **Step 1: Write the failing tests**

```csharp
using InputLocker.Core.Engine;

public class LockerEngineTests
{
    private sealed class FakeHooks : IHookSink
    {
        public bool IsSwallowing { get; set; }
    }
    private sealed class FakeCursor : ICursorGuard
    {
        public bool Confined { get; private set; }
        public int ReleaseCount { get; private set; }
        public void Confine() => Confined = true;
        public void Release() { Confined = false; ReleaseCount++; }
    }
    private sealed class FakeDevices : IDeviceControl
    {
        public List<string> Disabled { get; } = new();
        public List<string> Enabled { get; } = new();
        public IReadOnlyList<string> DisableTouchpads()
        {
            var ids = new List<string> { "HID\\001" };
            Disabled.AddRange(ids);
            return ids;
        }
        public void Enable(IReadOnlyList<string> ids) => Enabled.AddRange(ids);
    }

    private static (LockerEngine, FakeHooks, FakeCursor, FakeDevices) Make()
    {
        var h = new FakeHooks();
        var c = new FakeCursor();
        var d = new FakeDevices();
        return (new LockerEngine(h, c, d), h, c, d);
    }

    [Fact]
    public void Lock_Transitions_And_Activates()
    {
        var (e, h, c, d) = Make();
        e.Lock();
        Assert.Equal(LockerState.Locked, e.State);
        Assert.True(h.IsSwallowing);
        Assert.True(c.Confined);
        Assert.Single(d.Disabled);
    }

    [Fact]
    public void Lock_Is_Idempotent()
    {
        var (e, _, c, _) = Make();
        e.Lock();
        e.Lock();
        Assert.Equal(LockerState.Locked, e.State);
        Assert.True(c.Confined);
    }

    [Fact]
    public void Unlock_Restores()
    {
        var (e, h, c, d) = Make();
        e.Lock();
        e.Unlock();
        Assert.Equal(LockerState.Unlocked, e.State);
        Assert.False(h.IsSwallowing);
        Assert.False(c.Confined);
        Assert.Single(d.Enabled);
    }

    [Fact]
    public void Unlock_When_Unlocked_Does_Nothing()
    {
        var (e, _, c, _) = Make();
        e.Unlock();
        Assert.Equal(LockerState.Unlocked, e.State);
        Assert.Equal(0, c.ReleaseCount);
    }

    [Fact]
    public void ForceReset_From_Locked_Restores()
    {
        var (e, h, c, d) = Make();
        e.Lock();
        e.ForceReset();
        Assert.Equal(LockerState.Unlocked, e.State);
        Assert.False(h.IsSwallowing);
        Assert.False(c.Confined);
        Assert.Single(d.Enabled);
    }

    [Fact]
    public void StateChanged_Fires_For_Each_Transition()
    {
        var (e, _, _, _) = Make();
        var seen = new List<LockerState>();
        e.StateChanged += (_, to) => seen.Add(to);
        e.Lock();
        e.Unlock();
        Assert.Equal(new[] { LockerState.Locking, LockerState.Locked, LockerState.Unlocking, LockerState.Unlocked }, seen);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/InputLocker.Core.Tests --filter LockerEngineTests`
Expected: FAIL, types not found.

- [ ] **Step 3: Implement the types**

`CursorGuard` uses `ClipCursor`/`ShowCursor` and saves the original cursor position via `GetCursorPos` in `Confine`, restoring it in `Release`. `DeviceControl` is implemented in Task 6 — here create only the interface and a `CursorGuard`; `LockerEngine` depends on the interfaces so tests use fakes.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/InputLocker.Core.Tests --filter LockerEngineTests`
Expected: pass.

- [ ] **Step 5: Commit**

```bash
git add src/InputLocker.Core/Engine tests/InputLocker.Core.Tests/LockerEngineTests.cs src/InputLocker.Core/Hooks/HookService.cs
git commit -m "feat(core): add locker state machine, cursor guard, device interface"
```

---

### Task 6: DeviceControl (SetupAPI/CfgMgr32 PnP disable/enable)

**Files:**
- Create: `src/InputLocker.Core/Interop/DeviceApi.cs`
- Create: `src/InputLocker.Core/Engine/DeviceControl.cs`
- Test: covered by LockerEngine interface tests only; real device path is manual smoke.

**Interfaces:**
- Consumes: `IDeviceControl` (Task 5).
- Produces: `public sealed class DeviceControl : IDeviceControl` with a constructor `DeviceControl(Func<IEnumerable<string>> enumerateTouchpadIds)`. The default production factory `DeviceControl.Create()` enumerates Precision-Touchpad HID digitizer instance IDs via `SetupDiGetClassDevs` on the `HIDClass`/digitizer GUIDs and the friendly-name filter ported from `src/input_locker/overlay/touchpad_guard.py` (`_TOUCHPAD_MATCH`, `_TOUCHSCREEN_MATCH`).

- [ ] **Step 1: Write `DeviceApi.cs`**

Declare `SetupDiGetClassDevs`, `SetupDiEnumDeviceInfo`, `SetupDiGetDeviceRegistryProperty`, `SetupDiGetDeviceInstanceId`, `SetupDiSetClassInstallParams`, `SetupDiCallClassInstaller`, `SetupDiDestroyDeviceInfoList`, and the `SP_DEVINFO_DATA`, `SP_CLASSINSTALL_HEADER`, `SP_PROPCHANGE_PARAMS` structs. `SetupDiSetClassInstallParams` + `DICS_DISABLE`/`DICS_ENABLE` (`DIF_PROPERTYCHANGE`) is the supported, documented route.

- [ ] **Step 2: Implement `DeviceControl`**

`DisableTouchpads()` enumerates candidates, disables each via `DICS_DISABLE`, records the IDs it successfully disabled, and returns that list. `Enable(ids)` re-enables exactly those via `DICS_ENABLE`. Log any device where the state change fails and continue. Requires elevation (guaranteed by the app manifest).

- [ ] **Step 3: Build**

Run: `dotnet build src/InputLocker.Core`
Expected: 0 errors.

- [ ] **Step 4: Commit**

```bash
git add src/InputLocker.Core/Interop/DeviceApi.cs src/InputLocker.Core/Engine/DeviceControl.cs
git commit -m "feat(core): add in-process SetupAPI touchpad disable/enable"
```

---

### Task 7: PasswordHasher and SettingsStore

**Files:**
- Create: `src/InputLocker.Core/Settings/AppSettings.cs`
- Create: `src/InputLocker.Core/Settings/PasswordHasher.cs`
- Create: `src/InputLocker.Core/Settings/SettingsStore.cs`
- Create: `src/InputLocker.Core/Settings/AutostartService.cs`
- Test: `tests/InputLocker.Core.Tests/PasswordHasherTests.cs`, `tests/InputLocker.Core.Tests/SettingsStoreTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `public static class PasswordHasher`
    - `public static (string Hash, string Salt) Hash(string plaintext)`
    - `public static bool Verify(string candidate, string hash, string salt)` — constant-time.
  - `public sealed class AppSettings` with settable properties: `Alpha=120`, `LockOnLaunch=true`, `AudioFeedback=false`, `TouchpadsEnabled=true`, `Autostart=false`, `LockHotkey="F11"`, `UnlockHotkey="Ctrl+Alt+Shift+U"`, `PasswordHash=""`, `PasswordSalt=""`, and `bool HasPassword => !string.IsNullOrEmpty(PasswordHash)`.
  - `public sealed class SettingsStore`
    - ctor `SettingsStore(string path)`
    - `public static string DefaultPath()` → `%APPDATA%\InputLocker\settings.json`
    - `public AppSettings Load()` — returns defaults on missing/corrupt file.
    - `public void Save(AppSettings settings)` — atomic write (temp + `File.Replace`).

- [ ] **Step 1: Write the failing tests**

```csharp
using InputLocker.Core.Settings;

public class PasswordHasherTests
{
    [Fact]
    public void Hash_Then_Verify_True()
    {
        var (h, s) = PasswordHasher.Hash("s3cret");
        Assert.True(PasswordHasher.Verify("s3cret", h, s));
    }

    [Fact]
    public void Verify_Wrong_False()
    {
        var (h, s) = PasswordHasher.Hash("s3cret");
        Assert.False(PasswordHasher.Verify("wrong", h, s));
    }

    [Fact]
    public void Hash_Is_Salted()
    {
        var a = PasswordHasher.Hash("x");
        var b = PasswordHasher.Hash("x");
        Assert.NotEqual(a.Hash, b.Hash);
    }
}

public class SettingsStoreTests
{
    [Fact]
    public void RoundTrip_Preserves_Values()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        var store = new SettingsStore(path);
        var s = new AppSettings { Alpha = 200, LockHotkey = "F10" };
        store.Save(s);
        var loaded = store.Load();
        Assert.Equal(200, loaded.Alpha);
        Assert.Equal("F10", loaded.LockHotkey);
    }

    [Fact]
    public void Corrupt_File_Falls_Back_To_Defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        File.WriteAllText(path, "{ not json");
        Assert.Equal(120, new SettingsStore(path).Load().Alpha);
    }

    [Fact]
    public void Saved_File_Contains_No_Plaintext_Password()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var store = new SettingsStore(path);
        var (h, s) = PasswordHasher.Hash("hunter2");
        store.Save(new AppSettings { PasswordHash = h, PasswordSalt = s });
        var text = File.ReadAllText(path);
        Assert.DoesNotContain("hunter2", text);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test tests/InputLocker.Core.Tests --filter "PasswordHasherTests|SettingsStoreTests"`
Expected: FAIL, types not found.

- [ ] **Step 3: Implement**

`PasswordHasher` uses `Rfc2898DeriveBytes` with `HashAlgorithmName.SHA256`, 100_000 iterations, 16-byte salt from `RandomNumberGenerator`; verify uses `CryptographicOperations.FixedTimeEquals`. `SettingsStore` serializes with `System.Text.Json` (indented), writes to `path + ".tmp"` then `File.Replace` (or `File.Move(overwrite:true)` when the target doesn't exist), and `Load` catches all exceptions returning `new AppSettings()`. `AutostartService` (Task 10 consumes it) exposes `public static void Set(bool enabled, string exePath)` writing/removing `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value `InputLocker`.

- [ ] **Step 4: Run tests**

Run: `dotnet test tests/InputLocker.Core.Tests --filter "PasswordHasherTests|SettingsStoreTests"`
Expected: pass.

- [ ] **Step 5: Commit**

```bash
git add src/InputLocker.Core/Settings tests/InputLocker.Core.Tests/PasswordHasherTests.cs tests/InputLocker.Core.Tests/SettingsStoreTests.cs
git commit -m "feat(core): add settings store, PBKDF2 password hasher, autostart"
```

---

### Task 8: App shell — single instance, tray, overlay, password dialog

**Files:**
- Create: `src/InputLocker.App/App.xaml.cs` (expand), `src/InputLocker.App/SingleInstance.cs`
- Create: `src/InputLocker.App/Overlay/OverlayWindow.xaml(.cs)`
- Create: `src/InputLocker.App/UI/TrayIcon.cs`
- Create: `src/InputLocker.App/UI/PasswordDialog.xaml(.cs)`
- Copy: `assets/app_icon.ico` → `src/InputLocker.App/Assets/app.ico`

**Interfaces:**
- Consumes: `HookService`, `LockerEngine`, `SettingsStore`, `PasswordHasher`, `DeviceControl`, `CursorGuard`.
- Produces: a running elevated tray app; no public API for later tasks.

- [ ] **Step 1: Implement `SingleInstance`**

`public static class SingleInstance { public static bool Acquire(); }` using `new Mutex(true, "Global\\InputLocker.SingleInstance", out bool created)`; if not created, `MessageBox`-free: the second instance sends `WM_SHOWSETTINGS` via `PostMessage` to a known window title and returns false so `App.OnStartup` calls `Shutdown()`.

- [ ] **Step 2: Implement `OverlayWindow`**

XAML: `WindowStyle=None`, `AllowsTransparency=True`, `Background=#CC0A0F1A`, `Topmost`, `ShowInTaskbar=False`, `ResizeMode=NoResize`, a centered badge (port the badge from `dotnet/InputLocker/Views/OverlayWindow.xaml`). In code-behind `SourceInitialized`: apply `WS_EX_NOACTIVATE|TOOLWINDOW|LAYERED|TOPMOST`, `SetWindowPos(HWND_TOPMOST, … SWP_NOACTIVATE|SWP_SHOWWINDOW)`, and hook `WM_MOUSEACTIVATE` returning `MA_NOACTIVATEANDEAT` via `HwndSource.AddHook`. Expose `public void ShowLocked()`/`HideOverlay()` that position the window to the virtual desktop rect (`GetSystemMetrics` 76–79).

- [ ] **Step 3: Implement `TrayIcon`**

Wrap `System.Windows.Forms.NotifyIcon` with `ContextMenuStrip`: Lock, Unlock, Settings, Recover, Exit. Swap `Icon` between locked/unlocked assets (fall back to `SystemIcons.Shield` if no assets). Double-click toggles lock.

- [ ] **Step 4: Implement `App` wiring**

In `OnStartup`: acquire single instance; load settings; construct `DeviceControl.Create()`, `CursorGuard`, `HookService`, `LockerEngine`; wire `LockHotkeyPressed`/`UnlockHotkeyPressed` to `Dispatcher.Invoke` handlers; if settings `LockOnLaunch` call `Lock()`. Register `DispatcherUnhandledException` and `AppDomain.CurrentDomain.UnhandledException` → `engine.ForceReset(); hookService.Uninstall();` before exit. Implement `Unlock()` to show `PasswordDialog` when `settings.HasPassword` and only proceed on verified password.

- [ ] **Step 5: Implement `PasswordDialog`**

WPF modal with a masked box, Verify/Cancel; wrong password keeps the dialog open with an error line; Esc cancels (aborting the unlock).

- [ ] **Step 6: Build and manual smoke**

Run: `dotnet build src/InputLocker.App -c Release`
Expected: builds. Launch `src/InputLocker.App/bin/Release/net8.0-windows/InputLocker.exe` from Explorer, confirm one UAC, tray appears, no console. Press F11 → overlay; try typing → swallowed; unlock combo → returns to desktop.

- [ ] **Step 7: Commit**

```bash
git add src/InputLocker.App
git commit -m "feat(app): add elevated WPF shell, tray, overlay, password dialog"
```

---

### Task 9: SettingsWindow

**Files:**
- Create: `src/InputLocker.App/UI/SettingsWindow.xaml(.cs)`
- Modify: `src/InputLocker.App/App.xaml.cs` to open it from the tray.

**Interfaces:**
- Consumes: `SettingsStore`, `AppSettings`, `PasswordHasher`, `AutostartService`, `LockerEngine` (to re-apply hotkeys on save).
- Produces: no public API.

- [ ] **Step 1: Implement the window**

Dark card layout with: lock hotkey capture field, unlock hotkey capture field, opacity slider (0–255, live), lock-on-launch checkbox, audio-feedback checkbox, touchpad-block checkbox, autostart checkbox, password set/clear (set shows `PasswordDialog`-style entry and stores hash only), Save/Cancel. On Save: write via `SettingsStore.Save`, update `HookService.LockHotkey/UnlockHotkey`, apply `AutostartService.Set`, adjust overlay opacity.

- [ ] **Step 2: Build and smoke**

Run: `dotnet build src/InputLocker.App -c Release`; launch, open Settings from tray, change lock hotkey to F10, save, restart, confirm F10 locks.

- [ ] **Step 3: Commit**

```bash
git add src/InputLocker.App
git commit -m "feat(app): add settings window"
```

---

### Task 10: Publish script, README, and no-console verification

**Files:**
- Create: `build.ps1`
- Create: `README-v1.md`
- Modify: none

**Interfaces:** none.

- [ ] **Step 1: Write `build.ps1`**

Runs `dotnet publish src/InputLocker.App/InputLocker.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist` and prints the resulting `dist\InputLocker.exe` size.

- [ ] **Step 2: Verify single-exe output and no console**

Run `.\build.ps1`; confirm `dist\InputLocker.exe` exists and no other `.exe` besides it. Launch it; in Task Manager confirm the process has no child `conhost.exe`/`WindowsTerminal.exe` and no console window appears.

- [ ] **Step 3: Write `README-v1.md`**

Prereqs (Windows 10/11 x64), build, run, hotkeys, password, tray actions, known limitation: Win+L may still open the secure desktop until next sign-in (carry over `docs/WIN_L_LIMITATIONS.md`).

- [ ] **Step 4: Commit**

```bash
git add build.ps1 README-v1.md
git commit -m "build: add single-file publish script and v1 README"
```

---

### Task 11: Final verification and old-prototype cleanup

**Files:**
- Modify: `README.md` (point to v1), optionally remove `dotnet/InputLocker` prototype (separate explicit confirmation).

- [ ] **Step 1: Run the full test suite**

Run: `dotnet test InputLocker.sln`
Expected: all pass.

- [ ] **Step 2: Run the manual smoke checklist** (from the spec §7) on this machine and record results.

- [ ] **Step 3: Update `README.md`** to describe v1 as the product and the Python tree as legacy. Do not delete the prototype or Python tree without asking the user first.

- [ ] **Step 4: Commit**

```bash
git add README.md
git commit -m "docs: point README at v1 native rebuild"
```

---

## Self-Review Notes

- **Spec coverage:** no-console (Task 1 manifest/WinExe + Task 10 verification), elevation (Task 1 + Task 6), hotkeys (Task 2/4), overlay (Task 8), tray (Task 8), password (Task 7/8), settings (Task 7/9), touchpad (Task 6), autostart (Task 7/9), self-contained exe (Task 10). All spec §3–§8 items have a task.
- **Type consistency:** `IHookSink.IsSwallowing`, `ICursorGuard.Confine/Release`, `IDeviceControl.DisableTouchpads/Enable` are used identically in Tasks 4–8.
- **Review Focus tests:** hook-thread liveness (Task 4), restore-on-reset (Task 5 `ForceReset`), hotkey-in-filter (Task 2/4), wrong-password (Task 8 Step 5), second-instance (Task 8 Step 1).
- **Proportion:** plan carries signatures/interfaces/tests; bodies left to the implementer except where the algorithm is non-obvious (hook thread loop, SetupAPI sequence).
