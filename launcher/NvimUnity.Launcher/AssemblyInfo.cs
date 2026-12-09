using System.Runtime.CompilerServices;

// The launcher has a single entry point (Program.Main) and everything else is internal
// by design. The test project lives in the same repository and needs access to the
// config / platform logic to assert on it directly.
[assembly: InternalsVisibleTo("NvimUnity.Launcher.Tests")]
