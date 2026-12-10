using System.Runtime.CompilerServices;

// The App assembly (AssemblyName "InputLocker") reuses the internal Win32 surface
// in InputLocker.Core.Interop.NativeMethods.
[assembly: InternalsVisibleTo("InputLocker")]

// The test assembly exercises internal snapshot/decision helpers.
[assembly: InternalsVisibleTo("InputLocker.Core.Tests")]
