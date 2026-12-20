using System.Collections.Concurrent;
using ALNoor.Api.Features.Push;

namespace ALNoor.Api.Tests.Infrastructure;

/// <summary>Records class calls instead of sending them to Firebase.</summary>
public sealed class FakePushSender : IPushSender
{
    public ConcurrentQueue<(string Token, ClassCall Call)> Sent { get; } = new();

    public ConcurrentQueue<(string Token, StartClassCall Call)> StartClassSent { get; } = new();

    /// <summary>Tokens Firebase no longer knows.</summary>
    public ConcurrentDictionary<string, bool> Gone { get; } = new();

    public bool IsEnabled => true;

    public Task<PushResult> SendClassCallAsync(string deviceToken, ClassCall call, CancellationToken ct)
    {
        Sent.Enqueue((deviceToken, call));
        return Task.FromResult(Gone.ContainsKey(deviceToken) ? PushResult.TokenGone : PushResult.Sent);
    }

    public Task<PushResult> SendStartClassCallAsync(string deviceToken, StartClassCall call, CancellationToken ct)
    {
        StartClassSent.Enqueue((deviceToken, call));
        return Task.FromResult(Gone.ContainsKey(deviceToken) ? PushResult.TokenGone : PushResult.Sent);
    }
}
