using System;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using Jellyfin.Plugin.PlaybackReporting.Data;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.PlaybackReporting.Tests;

public sealed class StreamDiagnosticsTests
{
    [Theory]
    [InlineData("127.0.0.1", "Loopback")]
    [InlineData("::1", "Loopback")]
    [InlineData("::ffff:192.168.24.4", "Private IPv4")]
    [InlineData("172.31.0.5", "Private IPv4")]
    [InlineData("172.32.0.5", "Remote IPv4")]
    [InlineData("fd01::5", "Private IPv6")]
    [InlineData("2001:db8::5", "Remote IPv6")]
    public void OnlyReturnTheNetworkCategory(string address, string label)
        => Assert.Equal(label, StreamDiagnostics.NetworkLabel(IPAddress.Parse(address)));

    [Fact]
    public void OnlyTheLiveJobsOwnDeviceMayBeReported()
    {
        string[] args = ["-hwaccel", "cuda", "-codec:v:0", "hevc_nvenc", "-codec:a:0", "libfdk_aac", "-vf", "tonemap_cuda=bt709"];
        var hw = EncoderDetails.Decode(args, TranscodingJobType.Hls, [1, 1]);
        Assert.Equal(1, hw.GpuIndex);
        Assert.Equal("cuda", hw.Decoder);
        Assert.True(hw.ToneMapped && hw.OutputSdr && hw.Hls);
        Assert.Equal("hevc_nvenc", hw.VideoEncoder);
        Assert.Equal("libfdk_aac", hw.AudioEncoder);
        Assert.Null(EncoderDetails.Decode(args, TranscodingJobType.Hls, [0, 1]).GpuIndex);
        Assert.Null(EncoderDetails.Decode(args, TranscodingJobType.Hls, []).GpuIndex);
        Assert.Equal(0, EncoderDetails.Decode(args, TranscodingJobType.Hls, [0]).GpuIndex);
    }

    [Fact]
    public void SoftwareAndCopyDoNotClaimAnUnrelatedDeviceOrReturnArbitraryArguments()
    {
        var sw = EncoderDetails.Decode(["-i", "private-input", "-c:v", "libx264", "-c:a", "copy"], TranscodingJobType.Progressive, [1]);
        Assert.Equal("libx264", sw.VideoEncoder);
        Assert.Equal("copy", sw.AudioEncoder);
        Assert.Null(sw.GpuIndex);
        Assert.DoesNotContain("private-input", JsonSerializer.Serialize(sw));
        var unknown = EncoderDetails.Decode(["-codec:v", "private-value"], TranscodingJobType.Hls, []);
        Assert.Null(unknown.VideoEncoder);
        Assert.DoesNotContain("private-value", JsonSerializer.Serialize(unknown));
    }

    [Fact]
    public async Task ProxyHintsBelongOnlyToTheMatchingSessionAndExpireAtStop()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Path = "/Sessions/Playing/Progress";
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.22";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(context);
        var monitor = new StreamDiagnostics(accessor, Substitute.For<ITranscodeManager>());
        var item = new BaseItemDto { Id = Guid.NewGuid() };
        await using var session = new SessionInfo(Substitute.For<ISessionManager>(), NullLogger.Instance)
        {
            Id = "test", NowPlayingItem = item, DeviceId = "demo"
        };
        monitor.Observe(new PlaybackProgressEventArgs { Session = session, MediaInfo = item, PlaySessionId = "current" }, true);
        var detail = Assert.IsType<StreamDetails>(monitor.Describe(session));
        Assert.Equal("Remote IPv4 via proxy", detail.Connection);
        Assert.Equal("HTTPS", detail.Protocol);
        Assert.DoesNotContain("203.0.113.22", JsonSerializer.Serialize(detail));
        Assert.Null(detail.Encoder);
        session.NowPlayingItem = new BaseItemDto { Id = Guid.NewGuid() };
        Assert.Null(monitor.Describe(session));
        session.NowPlayingItem = item;
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.168.24.4");
        monitor.Observe(new PlaybackProgressEventArgs { Session = session, MediaInfo = item, PlaySessionId = "previous" });
        Assert.Equal(detail, monitor.Describe(session));
        monitor.Observe(new PlaybackStopEventArgs { Session = session, MediaInfo = item, PlaySessionId = "previous" });
        Assert.NotNull(monitor.Describe(session));
        monitor.Observe(new PlaybackStopEventArgs { Session = session, MediaInfo = item, PlaySessionId = "current" });
        Assert.Null(monitor.Describe(session));
        monitor.Observe(new PlaybackProgressEventArgs { Session = session, MediaInfo = item, IsAutomated = true });
        Assert.Null(monitor.Describe(session));
        monitor.Observe(new PlaybackProgressEventArgs { Session = session, MediaInfo = item, PlaySessionId = "new" }, true);
        Assert.Equal("Private IPv4", monitor.Describe(session)?.Connection);
        monitor.EndSession(null, new SessionEventArgs { SessionInfo = session });
        Assert.Null(monitor.Describe(session));
    }
}
