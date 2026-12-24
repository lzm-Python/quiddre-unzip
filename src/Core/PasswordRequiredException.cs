using System.IO;

namespace Quiddre.Core;

/// <summary>
/// 需要密码 / 密码不对。
///
/// 老代码是抛一个字面量 "PASSWORD"，界面上靠 ex.Message == "PASSWORD" 来判断要不要弹密码框，
/// 任何一处措辞改动都会让这条链断掉，所以换成专门类型。
/// </summary>
public sealed class PasswordRequiredException : IOException
{
    /// <summary>true 表示这次是"给了密码但不对"，false 表示"还没给密码"。</summary>
    public bool WrongGuess { get; }

    public PasswordRequiredException(bool wrongGuess, string? message = null)
        : base(message ?? (wrongGuess ? "密码不对，再输一次" : "这个压缩包设了密码，需要输入密码"))
        => WrongGuess = wrongGuess;
}

/// <summary>打不开的原因。界面据此决定给什么建议。</summary>
public enum OpenFailReason
{
    Password,
    MissingVolume,
    Truncated,
    Unsupported,
    EngineMissing,
    Corrupt,
    Unknown
}

/// <summary>
/// 打不开时抛这个，Message 直接就是给用户看的一整段人话，界面拿去弹框即可。
/// </summary>
public sealed class ArchiveOpenException : InvalidOperationException
{
    public OpenFailReason Reason { get; }
    public string? Detail { get; }

    /// <summary>兜底链每一跳的原始异常。诊断报告用，界面不显示。</summary>
    public IReadOnlyList<OpenDiagnosis.Attempt> Attempts { get; } = Array.Empty<OpenDiagnosis.Attempt>();

    public ArchiveOpenException(OpenFailReason reason, string message, string? detail = null,
                                IReadOnlyList<OpenDiagnosis.Attempt>? attempts = null)
        : base(message)
    {
        Reason = reason;
        Detail = detail;
        if (attempts != null) Attempts = attempts;
    }
}
