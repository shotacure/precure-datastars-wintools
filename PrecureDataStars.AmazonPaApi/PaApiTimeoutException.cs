using System;

namespace PrecureDataStars.AmazonPaApi;

/// <summary>
/// Creators API への 1 要求（トークンの取得を含む）が、間を置いて問い合わせ直しても時間切れだったことを表す。
/// 呼び出し側は、この例外を「Amazon に届かなかった」として扱い、前の値を残して次の回に確かめ直せる
/// （Amazon が答えたうえでのエラー〔HTTP 4xx・5xx〕とは別の型にしてある）。
/// </summary>
public sealed class PaApiTimeoutException : TimeoutException
{
    /// <summary>新しい <see cref="PaApiTimeoutException"/> を作る。</summary>
    /// <param name="message">どの要求が何回時間切れになったか。</param>
    /// <param name="innerException">最後の時間切れの例外（<see cref="System.Threading.Tasks.TaskCanceledException"/>）。</param>
    public PaApiTimeoutException(string message, Exception innerException) : base(message, innerException) { }
}
