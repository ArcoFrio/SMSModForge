using System.IO;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The editor's program file, under its two names.
    /// <para/>
    /// The build makes it <see cref="Built"/>, and every editor zip holds it so:
    /// the updaters of editors already out there (1.10.1 and before) look for that
    /// name in the zip they download, and refuse a zip without it. The setup puts
    /// it in as <see cref="Installed"/>, the name a person sees in their folder and
    /// Task Manager (the author, 2026-12-11) - and an update copies the new
    /// program over whichever of the two the folder holds.
    /// </summary>
    public static class EditorExe
    {
        public const string Built = "SMSModForge.exe";
        public const string Installed = "Starmaker ModForge.exe";

        /// <summary>The editor's program in a folder: the setup's name where the
        /// setup put it, the built one otherwise (a zip unpacked by hand, a build).</summary>
        public static string In(string folder)
        {
            string installed = Path.Combine(folder, Installed);
            return File.Exists(installed) ? installed : Path.Combine(folder, Built);
        }

        /// <summary>Whether a file name is the editor's program, under either name.</summary>
        public static bool Is(string fileName)
            => string.Equals(fileName, Built, System.StringComparison.OrdinalIgnoreCase)
               || string.Equals(fileName, Installed, System.StringComparison.OrdinalIgnoreCase);
    }
}
