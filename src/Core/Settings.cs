using System.IO;
using System.Text.Json;

namespace Quiddre.Core;

/// <summary>
/// 少量"记住一次就别再问"的用户设定，存在 <c>%LOCALAPPDATA%\Quiddre\unzip.json</c>。
///
/// 只有真正需要跨次记住的东西才放这里（目前只有一个：用户手工指定的 Oodle 解压库位置）。
/// 读写一律吞异常：配置坏了不能让整个程序起不来。
/// </summary>
public static class Settings
{
    private static readonly object Gate = new();
    private static Dictionary<string, string> _map = Load();

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quiddre", "unzip.json");

    /// <summary>用户手工指定的 oo2core dll 路径；没指定过就是 null。</summary>
    public static string? OodleDll
    {
        get
        {
            lock (Gate) return _map.TryGetValue("oodle", out var v) && v.Length > 0 ? v : null;
        }
        set
        {
            lock (Gate)
            {
                if (string.IsNullOrWhiteSpace(value)) _map.Remove("oodle");
                else _map["oodle"] = value!.Trim();
                SaveLocked();
            }
        }
    }

    private static Dictionary<string, string> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var json = File.ReadAllText(FilePath);
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return new Dictionary<string, string>(map ?? new(), StringComparer.OrdinalIgnoreCase);
        }
        catch { return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
    }

    private static void SaveLocked()
    {
        try
        {
            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_map, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
