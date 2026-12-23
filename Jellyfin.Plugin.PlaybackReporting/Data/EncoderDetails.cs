using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MediaBrowser.Controller.MediaEncoding;

namespace Jellyfin.Plugin.PlaybackReporting.Data;

/// <summary>Allowlisted facts only. Never return arguments, paths, process IDs or raw endpoints.</summary>
public sealed record EncoderDetails(
    [property: JsonPropertyName("videoEncoder")] string? VideoEncoder,
    [property: JsonPropertyName("audioEncoder")] string? AudioEncoder,
    [property: JsonPropertyName("decoder")] string? Decoder,
    [property: JsonPropertyName("toneMapped")] bool ToneMapped,
    [property: JsonPropertyName("outputSdr")] bool OutputSdr,
    [property: JsonPropertyName("hls")] bool Hls,
    [property: JsonPropertyName("gpuIndex")] int? GpuIndex,
    [property: JsonPropertyName("gpuName")] string? GpuName)
{
    public static EncoderDetails Read(Process process, TranscodingJobType type)
    {
        // On Linux an encoder launcher can exec a different FFmpeg command.
        // Read the actual argv, not user-controlled formatted log text.
        if (!OperatingSystem.IsLinux())
        {
            return Decode(process.StartInfo.ArgumentList, type, Array.Empty<int>());
        }

        var proc = $"/proc/{process.Id}";
        using var cmd = File.OpenRead(proc + "/cmdline");
        byte[] bytes = new byte[65536];
        var length = cmd.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length == 0 || length == bytes.Length || bytes[length - 1] != 0)
        {
            throw new IOException("Encoder arguments unavailable.");
        }

        string[] args = Encoding.UTF8.GetString(bytes, 0, length).Split('\0');
        var details = Decode(args, type, OpenDevices(proc));
        if (details.GpuIndex is not int index || !Directory.Exists("/proc/driver/nvidia/gpus"))
        {
            return details;
        }

        foreach (var card in Directory.EnumerateDirectories("/proc/driver/nvidia/gpus"))
        {
            var data = File.ReadAllText(Path.Combine(card, "information"));
            var minor = Regex.Match(data, @"(?m)^Device Minor:\s*(\d+)\s*$");
            var model = Regex.Match(data, @"(?m)^Model:[ \t]*([\w .-]{1,80})$");
            if (model.Success && int.TryParse(minor.Groups[1].Value, out var value) && value == index)
            {
                return details with { GpuName = model.Groups[1].Value.Trim() };
            }
        }

        return details;
    }

    private static IEnumerable<int> OpenDevices(string proc)
    {
        const int Limit = 2048;
        var descriptors = Directory.EnumerateFiles(proc + "/fd").Take(Limit + 1).ToArray();
        if (descriptors.Length > Limit)
        {
            // A partial scan cannot establish that the device is unique.
            yield break;
        }

        foreach (var fd in descriptors)
        {
            string? target;
            try
            {
                target = new FileInfo(fd).LinkTarget;
            }
            catch (IOException)
            {
                // Segment files open and close while the job runs.
                continue;
            }

            const string Prefix = "/dev/nvidia";
            if (target?.StartsWith(Prefix, StringComparison.Ordinal) == true &&
                int.TryParse(target.AsSpan(Prefix.Length), out int index) && index >= 0)
            {
                yield return index;
            }
        }
    }

    public static EncoderDetails Decode(IList<string> args, TranscodingJobType type, IEnumerable<int> devices)
    {
        string? Find(params string[] flags)
        {
            for (var i = args.Count - 2; i >= 0; --i)
            {
                if (flags.Contains(args[i], StringComparer.Ordinal))
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        var video = Find("-c:v", "-c:v:0", "-codec:v", "-codec:v:0");
        var audio = Find("-c:a", "-c:a:0", "-codec:a", "-codec:a:0");
        if (video is not ("copy" or "h264_nvenc" or "hevc_nvenc" or "av1_nvenc" or "libx264" or "libx265" or
            "libsvtav1" or "libvpx-vp9" or "h264_qsv" or "hevc_qsv" or "h264_vaapi" or "hevc_vaapi"))
        {
            video = null;
        }

        if (audio is not ("copy" or "aac" or "libfdk_aac" or "ac3" or "eac3" or "libopus" or "flac" or
            "libmp3lame" or "libvorbis" or "dca"))
        {
            audio = null;
        }

        var hw = Find("-hwaccel");
        var filter = Find("-vf", "-filter_complex") ?? string.Empty;
        bool usesCuda = hw == "cuda" || video?.EndsWith("_nvenc", StringComparison.Ordinal) == true;
        var gpu = usesCuda ? devices.Distinct().Take(2).ToArray() : [];
        bool toneMap = filter.Contains("tonemap", StringComparison.OrdinalIgnoreCase);
        return new EncoderDetails(
            video,
            audio,
            hw == "cuda" ? "cuda" : hw == "none" ? "software" : null,
            toneMap,
            toneMap && filter.Contains("bt709", StringComparison.OrdinalIgnoreCase),
            type == TranscodingJobType.Hls,
            gpu.Length == 1 ? gpu[0] : null,
            null);
    }
}
