using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// 便携配置：UTF-8 的 key=value 文本，绝不写注册表。
///
/// 路径优先级：
///   · 便携模式：exe 同目录已存在 KeyboardLock.ini → 读写该文件；
///   · 默认模式：%LocalAppData%\KeyboardLock\config.ini。
///
/// 写入先落 .tmp 再原子替换，掉电或强杀不会留下半截配置；
/// 文件缺失、乱码、截断或键值非法时静默回退默认值，绝不弹崩溃框。
/// </summary>
internal static class AppSettings
{
    public const string DefaultPassphrase = "unlock";
    public const string PortableFileName = "KeyboardLock.ini";

    private static readonly object sync = new object();
    private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

    private const uint MOVEFILE_REPLACE_EXISTING = 0x00000001;
    private const uint MOVEFILE_WRITE_THROUGH = 0x00000008;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileExW(string lpExistingFileName, string lpNewFileName, uint dwFlags);

    private static bool loaded;
    private static string configPath;
    private static string passphrase = DefaultPassphrase;
    private static LockPolicy.LockMode lockMode = LockPolicy.LockMode.Auto;
    private static LockPolicy.OsdMode osdMode = LockPolicy.OsdMode.AutoHide;

    /// <summary>当前口令（已归一化为小写 ASCII 字母/数字）。</summary>
    public static string Passphrase
    {
        get
        {
            EnsureLoaded();
            lock (sync)
                return passphrase;
        }
    }

    /// <summary>用户配置的锁定模式（Auto 会再经 <see cref="LockPolicy.ResolveScope"/> 解析）。</summary>
    public static LockPolicy.LockMode LockMode
    {
        get
        {
            EnsureLoaded();
            lock (sync)
                return lockMode;
        }
    }

    /// <summary>顶部悬浮胶囊显示模式。</summary>
    public static LockPolicy.OsdMode OsdMode
    {
        get
        {
            EnsureLoaded();
            lock (sync)
                return osdMode;
        }
    }

    /// <summary>当前实际读写的配置文件完整路径。</summary>
    public static string ConfigPath
    {
        get
        {
            EnsureLoaded();
            lock (sync)
                return configPath;
        }
    }

    /// <summary>首次访问时加载配置；之后复用内存值，避免每次读盘。</summary>
    public static void EnsureLoaded()
    {
        if (loaded)
            return;

        lock (sync)
        {
            if (loaded)
                return;

            string path = ResolveConfigPath(AppDomain.CurrentDomain.BaseDirectory);
            ResetDefaultsLocked();
            configPath = path;
            ParseFileLocked(path);
            loaded = true;
        }
    }

    /// <summary>更新口令：非法值自动回退默认口令；返回持久化是否成功（内存值仍会更新）。</summary>
    public static bool SetPassphrase(string value)
    {
        EnsureLoaded();
        lock (sync)
        {
            passphrase = NormalizePassphrase(value);
            return SaveLocked(configPath);
        }
    }

    public static bool SetLockMode(LockPolicy.LockMode value)
    {
        EnsureLoaded();
        lock (sync)
        {
            lockMode = value;
            return SaveLocked(configPath);
        }
    }

    public static bool SetOsdMode(LockPolicy.OsdMode value)
    {
        EnsureLoaded();
        lock (sync)
        {
            osdMode = value;
            return SaveLocked(configPath);
        }
    }

    /// <summary>
    /// 口令校验：仅允许 4~16 位 ASCII 字母或数字，保存前统一转小写。
    /// 空串、过短/过长、含空格或符号一律安全回退 "unlock"。
    /// </summary>
    public static string NormalizePassphrase(string value)
    {
        string normalized;
        return TryNormalizePassphrase(value, out normalized) ? normalized : DefaultPassphrase;
    }

    /// <summary>严格校验口令；合法时输出小写归一化结果。用于设置对话框拦截非法输入。</summary>
    public static bool TryNormalizePassphrase(string value, out string normalized)
    {
        normalized = null;
        if (value == null)
            return false;

        string trimmed = value.Trim();
        if (trimmed.Length < 4 || trimmed.Length > 16)
            return false;

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            bool ok = (c >= 'a' && c <= 'z')
                || (c >= 'A' && c <= 'Z')
                || (c >= '0' && c <= '9');
            if (!ok)
                return false;
        }

        normalized = trimmed.ToLowerInvariant();
        return true;
    }

    /// <summary>便携模式判定：exe 同目录存在 KeyboardLock.ini 就用它，否则用 LocalAppData。</summary>
    public static string ResolveConfigPath(string exeDirectory)
    {
        if (!string.IsNullOrEmpty(exeDirectory))
        {
            string portable = Path.Combine(exeDirectory, PortableFileName);
            if (File.Exists(portable))
                return portable;
        }

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local))
            local = exeDirectory;

        return Path.Combine(Path.Combine(local, "KeyboardLock"), "config.ini");
    }

    /// <summary>把任意路径作为配置源加载（测试用；不触碰真实 %LocalAppData%）。</summary>
    internal static void LoadFrom(string path)
    {
        lock (sync)
        {
            ResetDefaultsLocked();
            configPath = path;
            ParseFileLocked(path);
            loaded = true;
        }
    }

    /// <summary>序列化为 INI 文本（测试与落盘共用）。</summary>
    internal static string ToIniText()
    {
        lock (sync)
            return ToIniTextLocked();
    }

    /// <summary>原子写入指定路径（测试可指定独立临时目录）。</summary>
    internal static bool SaveTo(string path)
    {
        return WriteAtomic(path, ToIniText());
    }

    private static bool SaveLocked(string path)
    {
        return WriteAtomic(path, ToIniTextLocked());
    }

    private static string ToIniTextLocked()
    {
        StringBuilder sb = new StringBuilder(160);
        sb.Append("# KeyboardLock v3 portable settings").Append("\r\n");
        sb.Append("# UnlockPassphrase: 4~16 ASCII letters/digits").Append("\r\n");
        sb.Append("UnlockPassphrase=").Append(passphrase).Append("\r\n");
        sb.Append("LockMode=").Append(LockModeToken(lockMode)).Append("\r\n");
        sb.Append("OsdMode=").Append(OsdModeToken(osdMode)).Append("\r\n");
        return sb.ToString();
    }

    private static bool WriteAtomic(string path, string text)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        string temp = path + ".tmp";
        try
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            // 先写临时文件并 Flush(true) 落盘，再原子替换：掉电/强杀不会留下半截配置。
            using (FileStream stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None,
                4096, FileOptions.WriteThrough))
            using (StreamWriter writer = new StreamWriter(stream, Utf8NoBom))
            {
                writer.Write(text);
                writer.Flush();
                stream.Flush(true);
            }

            if (MoveFileExW(temp, path, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
                return true;

            // 少数文件系统不支持 WRITE_THROUGH（例如部分网络盘）：退化为覆盖复制，但临时文件已落盘。
            ReplaceByCopy(temp, path);
            return true;
        }
        catch (Exception)
        {
            TryDelete(temp);
            return false;
        }
    }

    private static void ReplaceByCopy(string temp, string path)
    {
        File.Copy(temp, path, true);
        File.Delete(temp);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception)
        {
        }
    }

    private static void ParseFileLocked(string path)
    {
        string[] lines;
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return;
            lines = File.ReadAllLines(path, Encoding.UTF8);
        }
        catch (Exception)
        {
            return;
        }

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line == null)
                continue;

            line = line.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '[')
                continue;

            int eq = line.IndexOf('=');
            if (eq <= 0)
                continue;

            string key = line.Substring(0, eq).Trim();
            string value = line.Substring(eq + 1).Trim();

            if (string.Equals(key, "UnlockPassphrase", StringComparison.OrdinalIgnoreCase))
                passphrase = NormalizePassphrase(value);
            else if (string.Equals(key, "LockMode", StringComparison.OrdinalIgnoreCase))
                lockMode = ParseLockMode(value);
            else if (string.Equals(key, "OsdMode", StringComparison.OrdinalIgnoreCase))
                osdMode = ParseOsdMode(value);
        }
    }

    private static LockPolicy.LockMode ParseLockMode(string value)
    {
        string v = value == null ? string.Empty : value.Trim();
        if (string.Equals(v, "BuiltInOnly", StringComparison.OrdinalIgnoreCase)
            || string.Equals(v, "BuiltIn", StringComparison.OrdinalIgnoreCase))
            return LockPolicy.LockMode.BuiltInOnly;
        if (string.Equals(v, "AllKeyboards", StringComparison.OrdinalIgnoreCase)
            || string.Equals(v, "All", StringComparison.OrdinalIgnoreCase))
            return LockPolicy.LockMode.AllKeyboards;
        if (string.Equals(v, "ExternalOnly", StringComparison.OrdinalIgnoreCase)
            || string.Equals(v, "External", StringComparison.OrdinalIgnoreCase))
            return LockPolicy.LockMode.ExternalOnly;
        return LockPolicy.LockMode.Auto;
    }

    private static LockPolicy.OsdMode ParseOsdMode(string value)
    {
        string v = value == null ? string.Empty : value.Trim();
        if (string.Equals(v, "PinnedWhileLocked", StringComparison.OrdinalIgnoreCase)
            || string.Equals(v, "Pinned", StringComparison.OrdinalIgnoreCase))
            return LockPolicy.OsdMode.PinnedWhileLocked;
        return LockPolicy.OsdMode.AutoHide;
    }

    private static string LockModeToken(LockPolicy.LockMode mode)
    {
        if (mode == LockPolicy.LockMode.BuiltInOnly)
            return "BuiltInOnly";
        if (mode == LockPolicy.LockMode.AllKeyboards)
            return "AllKeyboards";
        if (mode == LockPolicy.LockMode.ExternalOnly)
            return "ExternalOnly";
        return "Auto";
    }

    private static string OsdModeToken(LockPolicy.OsdMode mode)
    {
        return mode == LockPolicy.OsdMode.PinnedWhileLocked ? "PinnedWhileLocked" : "AutoHide";
    }

    private static void ResetDefaultsLocked()
    {
        passphrase = DefaultPassphrase;
        lockMode = LockPolicy.LockMode.Auto;
        osdMode = LockPolicy.OsdMode.AutoHide;
    }
}
