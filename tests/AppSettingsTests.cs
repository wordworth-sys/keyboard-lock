// AppSettings 便携配置单元测试：全部在独立临时目录执行，不触碰真实 %LocalAppData%。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal static class AppSettingsTests
{
    private static int failures;

    private static void Main()
    {
        var tests = new List<KeyValuePair<string, Action>>
        {
            Case("A1 配置文件缺失时安全回退默认值", TestDefaultsWhenMissing),
            Case("A2 口令归一化：大小写转小写、数字与 4~16 位边界", TestPassphraseNormalization),
            Case("A3 非法口令（过短/过长/符号/空格/空串）回退 unlock", TestInvalidPassphraseFallsBack),
            Case("A4 原子保存与重读一致性（口令/模式全部还原）", TestRoundTrip),
            Case("A5 保存后不残留 .tmp 临时文件", TestNoTempLeftBehind),
            Case("A6 损坏/乱码/截断 INI 容错且不崩溃", TestCorruptFileFallsBack),
            Case("A7 局部合法键、大小写键名与未知键混合解析", TestPartialAndCaseInsensitiveKeys),
            Case("A8 便携模式同目录 KeyboardLock.ini 优先于 LocalAppData", TestPortablePathPriority),
            Case("A9 SaveTo 自动创建不存在的多级目录", TestSaveCreatesDirectory),
            Case("A10 序列化文本稳定、口令始终小写、无 BOM", TestSerializedTextStable),
            Case("A11 带 BOM 的 UTF-8 配置仍能正确解析", TestUtf8BomFileLoads),
            Case("A12 LockMode/OsdMode 全枚举往返与非法值回退", TestEnumRoundTripAndFallback),
        };

        foreach (var t in tests)
        {
            int before = failures;
            t.Value();
            Console.WriteLine((failures == before ? "  ok   " : "  FAIL ") + t.Key);
        }

        Console.WriteLine(failures == 0
            ? "\nAll " + tests.Count + " settings tests passed."
            : "\n" + failures + " settings assertion(s) failed.");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    private static void TestDefaultsWhenMissing()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "missing.ini");
            AppSettings.LoadFrom(path);
            Check(AppSettings.Passphrase == "unlock", "default passphrase, got " + AppSettings.Passphrase);
            Check(AppSettings.LockMode == LockPolicy.LockMode.Auto, "default LockMode should be Auto");
            Check(AppSettings.OsdMode == LockPolicy.OsdMode.AutoHide, "default OsdMode should be AutoHide");
            Check(!File.Exists(path), "loading a missing file must not create it");
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    private static void TestPassphraseNormalization()
    {
        Check(AppSettings.NormalizePassphrase("Unlock") == "unlock", "mixed case should lower");
        Check(AppSettings.NormalizePassphrase("ABCD") == "abcd", "4-letter boundary");
        Check(AppSettings.NormalizePassphrase("  1234  ") == "1234", "surrounding spaces should be trimmed");
        Check(AppSettings.NormalizePassphrase("Pass99") == "pass99", "alphanumeric");
        Check(AppSettings.NormalizePassphrase("abcdefghijklmnop") == "abcdefghijklmnop", "16-letter boundary");
    }

    private static void TestInvalidPassphraseFallsBack()
    {
        Check(AppSettings.NormalizePassphrase("") == "unlock", "empty");
        Check(AppSettings.NormalizePassphrase(null) == "unlock", "null");
        Check(AppSettings.NormalizePassphrase("abc") == "unlock", "too short");
        Check(AppSettings.NormalizePassphrase("abcdefghijklmnopq") == "unlock", "17 chars too long");
        Check(AppSettings.NormalizePassphrase("ab-cd") == "unlock", "symbol");
        Check(AppSettings.NormalizePassphrase("abc d") == "unlock", "inner space");
        Check(AppSettings.NormalizePassphrase("密码abcd") == "unlock", "non-ASCII");
    }

    private static void TestRoundTrip()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "config.ini");
            AppSettings.LoadFrom(path);
            Check(AppSettings.SetPassphrase("Abc123"), "SetPassphrase should persist");
            Check(AppSettings.SetLockMode(LockPolicy.LockMode.ExternalOnly), "SetLockMode should persist");
            Check(AppSettings.SetOsdMode(LockPolicy.OsdMode.PinnedWhileLocked), "SetOsdMode should persist");

            AppSettings.LoadFrom(path);
            Check(AppSettings.Passphrase == "abc123", "round-trip passphrase, got " + AppSettings.Passphrase);
            Check(AppSettings.LockMode == LockPolicy.LockMode.ExternalOnly, "round-trip LockMode");
            Check(AppSettings.OsdMode == LockPolicy.OsdMode.PinnedWhileLocked, "round-trip OsdMode");
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    private static void TestNoTempLeftBehind()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "config.ini");
            AppSettings.LoadFrom(path);
            AppSettings.SetPassphrase("test1");
            AppSettings.SetPassphrase("test2");
            Check(File.Exists(path), "config should exist after save");
            Check(!File.Exists(path + ".tmp"), "temporary file must be gone after atomic replace");
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    private static void TestCorruptFileFallsBack()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "config.ini");
            File.WriteAllText(path, "\u0000\u0001 not a config\n===\nUnlockPassphrase=\nLockMode=\nOsdMode=???\n", Encoding.UTF8);
            AppSettings.LoadFrom(path);
            Check(AppSettings.Passphrase == "unlock", "empty passphrase should fall back");
            Check(AppSettings.LockMode == LockPolicy.LockMode.Auto, "empty LockMode should fall back Auto");
            Check(AppSettings.OsdMode == LockPolicy.OsdMode.AutoHide, "unknown OsdMode should fall back AutoHide");
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    private static void TestPartialAndCaseInsensitiveKeys()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "config.ini");
            File.WriteAllText(path,
                "# comment\r\n[Settings]\r\nlockmode=BuiltInOnly\r\nOSDMODE=PinnedWhileLocked\r\nUnlockPassphrase=Nump4\r\nUnknownKey=whatever\r\n",
                Encoding.UTF8);
            AppSettings.LoadFrom(path);
            Check(AppSettings.LockMode == LockPolicy.LockMode.BuiltInOnly, "case-insensitive LockMode");
            Check(AppSettings.OsdMode == LockPolicy.OsdMode.PinnedWhileLocked, "case-insensitive OsdMode");
            Check(AppSettings.Passphrase == "nump4", "passphrase lowercased");
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    private static void TestPortablePathPriority()
    {
        string dir = NewTempDir();
        try
        {
            string portable = Path.Combine(dir, AppSettings.PortableFileName);
            File.WriteAllText(portable, "UnlockPassphrase=port\r\n", Encoding.UTF8);
            Check(AppSettings.ResolveConfigPath(dir) == portable, "existing portable ini must win");

            File.Delete(portable);
            string fallback = AppSettings.ResolveConfigPath(dir);
            Check(fallback != portable, "missing portable ini must fall back");
            Check(fallback.EndsWith("config.ini", StringComparison.OrdinalIgnoreCase), "fallback should be config.ini");
            Check(fallback.IndexOf("KeyboardLock", StringComparison.OrdinalIgnoreCase) >= 0, "fallback should live under KeyboardLock");
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    private static void TestSaveCreatesDirectory()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "nested", "deeper", "config.ini");
            Check(AppSettings.SaveTo(path), "SaveTo should create directories");
            Check(File.Exists(path), "nested config should exist");
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    private static void TestSerializedTextStable()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "config.ini");
            AppSettings.LoadFrom(path);
            AppSettings.SetPassphrase("MiXeD1");
            string text = AppSettings.ToIniText();
            Check(text.IndexOf("UnlockPassphrase=mixed1", StringComparison.Ordinal) >= 0, "serialized passphrase must be lowercase");
            Check(text.IndexOf("LockMode=Auto", StringComparison.Ordinal) >= 0, "serialized LockMode token");
            Check(text.IndexOf("OsdMode=AutoHide", StringComparison.Ordinal) >= 0, "serialized OsdMode token");

            byte[] bytes = File.ReadAllBytes(path);
            Check(bytes.Length < 3 || !(bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), "config must be UTF-8 without BOM");
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    private static void TestUtf8BomFileLoads()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "config.ini");
            string text = "UnlockPassphrase=bomtest\r\nLockMode=AllKeyboards\r\n";
            File.WriteAllBytes(path, new UTF8Encoding(true).GetPreamble());
            byte[] body = new UTF8Encoding(false).GetBytes(text);
            using (FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write))
                fs.Write(body, 0, body.Length);

            AppSettings.LoadFrom(path);
            Check(AppSettings.Passphrase == "bomtest", "BOM file passphrase, got " + AppSettings.Passphrase);
            Check(AppSettings.LockMode == LockPolicy.LockMode.AllKeyboards, "BOM file LockMode");
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    private static void TestEnumRoundTripAndFallback()
    {
        string dir = NewTempDir();
        try
        {
            string path = Path.Combine(dir, "config.ini");
            AppSettings.LoadFrom(path);
            AppSettings.SetLockMode(LockPolicy.LockMode.AllKeyboards);
            AppSettings.LoadFrom(path);
            Check(AppSettings.LockMode == LockPolicy.LockMode.AllKeyboards, "AllKeyboards round-trip");

            File.WriteAllText(path, "LockMode=SomethingElse\r\nOsdMode=SomethingElse\r\n", Encoding.UTF8);
            AppSettings.LoadFrom(path);
            Check(AppSettings.LockMode == LockPolicy.LockMode.Auto, "unknown LockMode should fall back Auto");
            Check(AppSettings.OsdMode == LockPolicy.OsdMode.AutoHide, "unknown OsdMode should fall back AutoHide");
        }
        finally
        {
            DeleteDir(dir);
        }
    }

    private static string NewTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "KeyboardLockTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
        catch (Exception)
        {
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok)
        {
            failures++;
            Console.WriteLine("  FAIL: " + message);
        }
    }

    private static KeyValuePair<string, Action> Case(string name, Action body)
    {
        return new KeyValuePair<string, Action>(name, body);
    }
}
