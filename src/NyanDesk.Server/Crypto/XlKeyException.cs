namespace NyanDesk.Server.Crypto;

/// <summary>Reason a <c>.xlkey</c> operation failed.</summary>
public enum XlKeyFailure
{
    /// <summary>The file does not exist.</summary>
    Missing = 0,

    /// <summary>The file header is truncated or has invalid parameters.</summary>
    InvalidFormat = 1,

    /// <summary>The file version is not understood by this build.</summary>
    UnsupportedVersion = 2,

    /// <summary>The file was created on a different machine.</summary>
    MachineMismatch = 3,

    /// <summary>The master key is wrong or the ciphertext was tampered with.</summary>
    AuthenticationFailed = 4,
}

/// <summary>Raised when <c>.xlkey</c> cannot be read, written or authenticated.</summary>
public sealed class XlKeyException : Exception
{
    /// <summary>Creates the exception with a classification and message.</summary>
    public XlKeyException(XlKeyFailure failure, string message)
        : base(message)
    {
        Failure = failure;
    }

    /// <summary>Creates the exception with a classification, message and inner cause.</summary>
    public XlKeyException(XlKeyFailure failure, string message, Exception innerException)
        : base(message, innerException)
    {
        Failure = failure;
    }

    /// <summary>Classification of the failure.</summary>
    public XlKeyFailure Failure { get; }
}
