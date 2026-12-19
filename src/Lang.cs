using System;
using System.IO;

namespace GptDegradeCheck
{
    /// <summary>UI language. English unless language.txt next to the exe says "zh".</summary>
    static class Lang
    {
        static readonly string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "language.txt");

        /// <summary>Language of this run; a change saved in settings applies on the next start.</summary>
        public static readonly bool Chinese = Load();

        public static string T(string en, string zh) => Chinese ? zh : en;

        static bool Load()
        {
            try { return File.Exists(FilePath) && File.ReadAllText(FilePath).Trim().Equals("zh", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static void Save(bool chinese) => File.WriteAllText(FilePath, chinese ? "zh" : "en");
    }
}
