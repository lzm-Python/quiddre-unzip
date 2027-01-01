using System.IO;
using System.Text;

namespace Quiddre.Core;

public static class ArchiveOpener
{
    /// <summary>
    /// 按识别结果走一条专用解码。这是"第一跳"，单条路径，不做兜底。
    /// 界面上一般用 <see cref="OpenSmart"/>，它会在这一跳失败时自动换引擎再试。
    /// </summary>
    public static IArchiveSource Open(string path, string? password = null, Encoding? legacy = null)
    {
        var fmt = FormatDb.Resolve(path);
        // 分卷：点到 .002 / .r01 / .z03 / .part2.rar 都先回到第一卷
        string target = Formats.Volumes.VolumeResolver.ToOpenable(path);

        switch (fmt.Kind)
        {
            case ReaderKind.Sharp:
                return ArchiveSession.Open(target, password, legacy);

            case ReaderKind.Mpq:
                return Formats.Mpq.MpqSource.Open(target);

            case ReaderKind.Zoo:
                return Formats.Zoo.ZooSource.Open(target);

            case ReaderKind.QuP:
                return Formats.QuP.QuPSource.Open(target);

            case ReaderKind.UnityWeb:
                return Formats.Unity.UnityWebSource.Open(target);

            case ReaderKind.UnityBundle:
                return Formats.Unity.UnityBundleSource.Open(target);

            case ReaderKind.UnrealPak:
                return Formats.Unreal.UnrealPakSource.Open(target, password);

            case ReaderKind.Cpk:
                return Formats.Cpk.CpkSource.Open(target);

            case ReaderKind.Psarc:
                return Formats.Psarc.PsarcSource.Open(target);

            case ReaderKind.Xp3:
                return Formats.Xp3.Xp3Source.Open(target);

            case ReaderKind.GodotPck:
                return Formats.Godot.GodotPckSource.Open(target);

            case ReaderKind.Brotli:
                return Formats.Streams.BrotliSource.Open(target);

            case ReaderKind.Lzop:
                return Formats.Streams.LzopSource.Open(target);

            case ReaderKind.Vmdk:
            case ReaderKind.Qcow2:
            case ReaderKind.SevenZip:
                // 7z.exe 找不到时退回内置引擎，别把格式直接判死
                if (Formats.External.SevenZipSource.FindEngine() != null)
                    return Formats.External.SevenZipSource.Open(target, password);
                return ArchiveSession.Open(target, password, legacy);

            case ReaderKind.StuffIt:
                throw new NotSupportedException(
                    "这是 Mac 上的 StuffIt 压缩（.sit/.sitx）。它的解码器有版权限制，这个版本能做到的是认出格式，" +
                    "解压需要另装 StuffIt Expander 或 The Unarchiver。");

            default:
                throw new InvalidOperationException("不支持的格式：" + fmt.Name);
        }
    }

    /// <summary>
    /// 带兜底链的打开：专用解码 → 7-Zip 内核 → 通用解码，三跳都不成再翻成人话。
    ///
    /// 兜底的用处是"认错格式"和"读不了这个变种"这两种情况：比如某个 rar 的压缩版本专用解码不认，
    /// 但 7-Zip 内核认；某个 cab 通用解码解不开，7-Zip 内核能解。
    /// 密码类信号不做兜底，直接抛给界面去弹密码框，免得用户输一次密码被吞掉。
    /// </summary>
    public static IArchiveSource OpenSmart(string path, string? password = null)
    {
        var fmt = FormatDb.Resolve(path);
        var attempts = new List<OpenDiagnosis.Attempt>();

        try
        {
            return Open(path, password);
        }
        catch (OperationCanceledException) { throw; }
        catch (PasswordRequiredException) { throw; }
        catch (Exception ex)
        {
            // 需要密钥/密码的这种，第一步就把话说清楚了，不要再兜底，直接交回界面去问密码
            if (MentionsPassword(ex.Message) && fmt.Kind == ReaderKind.UnrealPak)
                throw new PasswordRequiredException(password != null, ex.Message);

            // Oodle 解压库缺失/位数不对：包本身没问题，别让兜底链把它说成“文件坏了”
            if (ex.Message.Contains("Oodle") && ex.Message.Contains("oo2core"))
                throw new ArchiveOpenException(OpenFailReason.EngineMissing, ex.Message,
                    "Oodle 解压库缺失或加载失败", attempts);

            attempts.Add(new OpenDiagnosis.Attempt("专用解码", ex));
        }

        string? engine = Formats.External.SevenZipSource.FindEngine();
        if (engine == null)
        {
            attempts.Add(new OpenDiagnosis.Attempt("7-Zip 内核",
                new InvalidOperationException("没找到随包的 " + Formats.External.SevenZipSource.EngineFileName)));
        }
        else
        {
            try
            {
                return Formats.External.SevenZipSource.Open(path, password);
            }
            catch (OperationCanceledException) { throw; }
            catch (PasswordRequiredException) { throw; }
            catch (Exception ex)
            {
                attempts.Add(new OpenDiagnosis.Attempt("7-Zip 内核", ex));
            }
        }

        if (fmt.Kind != ReaderKind.Sharp)
        {
            try
            {
                return ArchiveSession.Open(path, password);
            }
            catch (OperationCanceledException) { throw; }
            catch (PasswordRequiredException) { throw; }
            catch (Exception ex)
            {
                attempts.Add(new OpenDiagnosis.Attempt("通用解码", ex));
            }
        }

        throw OpenDiagnosis.Explain(path, password, attempts);
    }

    private static bool MentionsPassword(string? message) =>
        message != null && (message.Contains("密码") || message.Contains("密钥") || message == "PASSWORD");
}
