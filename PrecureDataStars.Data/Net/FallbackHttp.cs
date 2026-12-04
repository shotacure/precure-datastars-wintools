using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace PrecureDataStars.Data.Net;

/// <summary>
/// 宛先の住所（IPv6・IPv4）を 1 つずつ短い時間で試し、つながらなければ次の住所へ移る <see cref="HttpClient"/> を作る。
/// <para>
/// .NET の既定のつなぎ方は、名前に IPv6 の住所があると先にそこへつなぎに行き、手元の IPv6 の経路が通っていないと
/// <see cref="HttpClient.Timeout"/> まで待ったうえで要求ごと失敗する（IPv4 へは移らない）。
/// 本番デプロイの前後で外の API（YouTube Data API・Search Console・IndexNow）を呼ぶ道具は、この部品の
/// <see cref="CreateClient"/> で作る。住所は名前解決の返した順を保ったまま IPv6 と IPv4 を交互に並べて試すので、
/// IPv6 が通らないときも 1 つめの住所の待ち（<see cref="ConnectTimeoutPerAddress"/>）だけで IPv4 へ移る。
/// </para>
/// </summary>
public static class FallbackHttp
{
    /// <summary>1 つの住所へのつなぎを待つ時間。これを過ぎたら次の住所へ移る。</summary>
    public static readonly TimeSpan ConnectTimeoutPerAddress = TimeSpan.FromSeconds(5);

    /// <summary>住所を 1 つずつ試すつなぎ方の <see cref="HttpClient"/> を作る。</summary>
    /// <param name="timeout">要求全体の時間切れ（<see cref="HttpClient.Timeout"/>）。</param>
    public static HttpClient CreateClient(TimeSpan timeout)
        => new(CreateHandler()) { Timeout = timeout };

    /// <summary>住所を 1 つずつ試すつなぎ方の <see cref="SocketsHttpHandler"/> を作る。</summary>
    public static SocketsHttpHandler CreateHandler()
        => new() { ConnectCallback = ConnectAsync };

    /// <summary>
    /// 名前を解決し、IPv6 と IPv4 を交互に並べた住所を順に <see cref="ConnectTimeoutPerAddress"/> ずつ試して、最初につながったものを返す。
    /// 呼び出し側の取り消し（要求の時間切れを含む）は、試している途中でもそのまま伝える。
    /// </summary>
    private static async ValueTask<System.IO.Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        string host = context.DnsEndPoint.Host;
        int port = context.DnsEndPoint.Port;
        IPAddress[] resolved = IPAddress.TryParse(host, out var literal)
            ? new[] { literal }
            : await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        var addresses = Interleave(resolved);

        Exception? last = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            using var perAddress = CancellationTokenSource.CreateLinkedTokenSource(ct);
            perAddress.CancelAfter(ConnectTimeoutPerAddress);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, port), perAddress.Token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // この住所にはつながらなかった（時間切れ・拒否・経路なし）。次の住所へ移る。
                socket.Dispose();
                last = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        throw new HttpRequestException($"{host}:{port} のどの住所にもつながりませんでした。", last);
    }

    /// <summary>
    /// 住所を、名前解決の返した順を保ったまま、先頭の住所の種類（IPv6・IPv4）から種類を交互に並べ直す（RFC 8305 の並べ方）。
    /// 大きなサービスは IPv6 の住所を何個も先に返すので、そのままの順だと IPv6 が通らないときに IPv4 へ着く前に要求の時間切れになる。
    /// </summary>
    internal static System.Collections.Generic.List<IPAddress> Interleave(IPAddress[] resolved)
    {
        var first = new System.Collections.Generic.Queue<IPAddress>();
        var second = new System.Collections.Generic.Queue<IPAddress>();
        AddressFamily? firstFamily = resolved.Length > 0 ? resolved[0].AddressFamily : null;
        foreach (var a in resolved) (a.AddressFamily == firstFamily ? first : second).Enqueue(a);

        var ordered = new System.Collections.Generic.List<IPAddress>(resolved.Length);
        while (first.Count > 0 || second.Count > 0)
        {
            if (first.Count > 0) ordered.Add(first.Dequeue());
            if (second.Count > 0) ordered.Add(second.Dequeue());
        }
        return ordered;
    }
}
