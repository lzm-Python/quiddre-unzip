using System.IO;
using System.IO.Compression;

namespace Quiddre.Core.Formats;

public sealed class ApkInfo
{
    public string Package = "";
    public string VersionName = "";
    public string VersionCode = "";
    public string AppLabel = "";
    public string MinSdk = "";
    public string TargetSdk = "";
    public string MainActivity = "";
    public List<string> Permissions = new();
    public List<string> Features = new();
    public string Errors = "";
}

public static class ApkInspector
{
    public static ApkInfo Inspect(string apkPath)
    {
        var info = new ApkInfo();
        try
        {
            using var zip = ZipFile.OpenRead(apkPath);
            var manifest = zip.GetEntry("AndroidManifest.xml");
            if (manifest == null) { info.Errors = "包里没有 AndroidManifest.xml"; return info; }

            byte[] bytes;
            using (var s = manifest.Open())
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                bytes = ms.ToArray();
            }

            var doc = AxmlDocument.Parse(bytes);
            FillFromManifest(doc, info);

            var arsc = zip.GetEntry("resources.arsc");
            if (arsc != null && info.AppLabel.StartsWith("@"))
            {
                using var s = arsc.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                var table = ArscTable.Parse(ms.ToArray());
                string? label = table.Resolve(info.AppLabel);
                if (!string.IsNullOrWhiteSpace(label)) info.AppLabel = label!;
            }
        }
        catch (Exception ex)
        {
            info.Errors = ex.Message;
        }
        return info;
    }

    private static void FillFromManifest(AxmlDocument doc, ApkInfo info)
    {
        foreach (var el in doc.AllElements())
        {
            switch (el.Name)
            {
                case "manifest":
                    info.Package = Get(el, "package");
                    info.VersionName = Get(el, "versionName");
                    info.VersionCode = Get(el, "versionCode");
                    break;
                case "uses-sdk":
                    info.MinSdk = Get(el, "minSdkVersion");
                    info.TargetSdk = Get(el, "targetSdkVersion");
                    break;
                case "uses-permission":
                    var p = Get(el, "name");
                    if (p.Length > 0) info.Permissions.Add(p);
                    break;
                case "uses-feature":
                    var f = Get(el, "name");
                    if (f.Length > 0) info.Features.Add(f);
                    break;
                case "application":
                    if (info.AppLabel.Length == 0) info.AppLabel = Get(el, "label");
                    break;
                case "activity":
                    if (info.MainActivity.Length == 0) info.MainActivity = Get(el, "name");
                    break;
            }
        }
        if (info.Permissions.Count > 0)
            info.Permissions = info.Permissions.Distinct().ToList();
    }

    private static string Get(AxmlDocument.Element el, string name) =>
        el.Attributes.TryGetValue(name, out var v) ? v : "";
}
