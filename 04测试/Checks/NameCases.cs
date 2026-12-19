using System;
namespace Harbor;
public static class NameCases
{
    public static void Run()
    {
        (string Name, bool Valid)[] cases =
        [
            ("CON", false), ("CON.txt", false), ("PRN.tar.gz", false), ("NUL.", false), ("COM1.log", false), ("LPT9", false),
            ("..", false), (".", false), ("C:name", false), ("a/b", false), ("a\\b", false), ("..\\file", false),
            ("a\tb", false), ("a\nb", false), ("a\rb", false), ("\0", false), ("a\u0001b", false),
            ("a.", false), ("a ", false), ("a. ", false),
            ("中文", true), ("报告 2024.docx", true), ("photo.tar.gz", true), ("a.b.c.d", true), ("CONSOLE.txt", true), ("file.min.js", true),
        ];
        foreach (var (name, valid) in cases)
        {
            bool ok;
            try { ok = (NameCheck.Error(name) is null) == valid; }
            catch (Exception ex) { throw new InvalidOperationException($"NameCheck.Error threw for {name}: {ex.Message}", ex); }
            if (!ok) throw new InvalidOperationException($"Case failed: {name} expected {(valid ? "null" : "error")}");
        }
    }
}
