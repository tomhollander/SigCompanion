namespace SigCompanion.Lib.Sigen;

/// <summary>
/// Thrown when the Sigen API returns an unsuccessful result code.
/// </summary>
public sealed class SigenApiException : InvalidOperationException
{
    public SigenApiException(int code, string? apiMessage)
        : base(string.IsNullOrWhiteSpace(apiMessage)
            ? $"Sigen API request failed with code {code}."
            : $"Sigen API request failed with code {code}: {apiMessage}")
    {
        Code = code;
    }

    public int Code { get; }
}
