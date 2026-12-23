/*
Copyright(C) 2018

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program. If not, see<http://www.gnu.org/licenses/>.
*/

import { div, el, id, report, text } from './configurationpage?name=report_ui.js';

// Only return a connection category. A loopback endpoint may be a reverse
// proxy; it is not evidence that a stream is being watched on the LAN.
function connectionLabel(endpoint) {
    const address = String(endpoint || '')
        .trim()
        .toLowerCase()
        .replace(/^\[([^\]]+)\](?::\d+)?$/, '$1')
        .replace(/^::ffff:/, '')
        .replace(/^(\d+\.\d+\.\d+\.\d+):\d+$/, '$1');
    if (!address) return 'Unknown network';
    if (address === '::1' || address === 'localhost' || /^127\./.test(address)) return 'Proxy / loopback';
    if (/^(10\.|172\.(1[6-9]|2\d|3[01])\.|192\.168\.|169\.254\.)/.test(address)) return 'Private IPv4';
    if (/^\d+\.\d+\.\d+\.\d+$/.test(address)) return 'Remote IPv4';
    if (address.includes(':'))
        return /^(f[cd][\da-f]{2}|fe[89ab][\da-f]):/.test(address) ? 'Private IPv6' : 'Remote IPv6';
    return 'Unknown network';
}
const codecNames = {
    hevc: 'HEVC',
    h265: 'HEVC',
    h264: 'H.264',
    avc: 'H.264',
    ac3: 'AC-3',
    eac3: 'E-AC-3',
    truehd: 'TrueHD',
    subrip: 'SRT',
    hdmv_pgs_subtitle: 'PGS'
};
const accelerationNames = {
    nvenc: 'NVENC',
    qsv: 'Quick Sync',
    vaapi: 'VA-API',
    videotoolbox: 'VideoToolbox',
    amf: 'AMF',
    v4l2m2m: 'V4L2',
    rkmpp: 'RKMPP'
};
function codec(name) {
    const key = String(name || '').toLowerCase();
    return codecNames[key] || key.toUpperCase() || 'Unknown';
}
function rate(value) {
    return value > 0
        ? value < 1000000
            ? `${Math.round(value / 1000)} kbps`
            : `${(value / 1000000).toFixed(2)} Mbps`
        : '';
}
function channels(count) {
    return { 1: 'Mono', 2: 'Stereo', 6: '5.1', 8: '7.1' }[count] || (count ? `${count} ch` : '');
}
function resolution(width, height) {
    return width && height ? `${width}×${height}` : height ? `${height}p` : '';
}
function signal(video) {
    const tags = {
        DOVIWithHDR10Plus: 'Dolby Vision / HDR10+',
        DOVIWithHDR10: 'Dolby Vision / HDR10',
        DOVI: 'Dolby Vision',
        HDR10Plus: 'HDR10+'
    };
    const type = video?.VideoRangeType;
    return tags[type] || (type && type !== 'Unknown' ? type : video?.VideoRange === 'Unknown' ? '' : video?.VideoRange);
}
const joinInfo = (...bits) => bits.filter(Boolean).join(' · ');

function videoProcessing(tx, job, copy) {
    if (copy) return 'Copy';
    if (!tx) return 'Unknown';
    const encoder = job?.videoEncoder || '';
    if (/^(libx26[45]|libsvtav1|libvpx|mpeg[24]video)/.test(encoder)) return 'SW · CPU';
    const reported = String(tx.HardwareAccelerationType || '').toLowerCase();
    const engine = accelerationNames[encoder.split('_').pop()] || accelerationNames[reported];
    if (engine) return `HW · ${engine}`;
    return reported === 'none' ? 'SW · CPU' : 'Unconfirmed';
}

function playMethod(method, tx) {
    if (method === 'DirectPlay') return 'Direct play';
    if (tx?.IsVideoDirect && tx.IsAudioDirect) return 'Remux';
    if (tx?.IsVideoDirect && tx.IsAudioDirect === false) return 'Audio transcode';
    if (tx || method === 'Transcode') return 'Transcode';
    return method === 'DirectStream' ? 'Direct stream' : 'Playback';
}

export function pipeline(session, job) {
    const item = session.NowPlayingItem,
        play = session.PlayState || {};
    const source = item.MediaSources?.find((v) => id(v.Id) === id(play.MediaSourceId)) || item;
    const streams = source.MediaStreams || item.MediaStreams || [];
    const pick = (kind, index) => {
        const tracks = streams.filter((t) => t.Type === kind && !t.IsExternal && !t.IsAttachedPicture);
        if (index != null && index >= 0) return streams.find((t) => t.Type === kind && t.Index === index);
        return tracks.find((t) => t.IsDefault) || tracks[0];
    };
    const video = pick('Video'),
        audio = pick('Audio', play.AudioStreamIndex);
    const sub =
        play.SubtitleStreamIndex >= 0 && play.SubtitleStreamIndex != null
            ? pick('Subtitle', play.SubtitleStreamIndex)
            : null;
    const tx = play.PlayMethod === 'DirectPlay' ? null : session.TranscodingInfo;
    const direct = play.PlayMethod === 'DirectPlay';
    const videoCopy = direct || tx?.IsVideoDirect === true;
    const audioCopy = direct || tx?.IsAudioDirect === true;
    const network = joinInfo(job?.connection || connectionLabel(session.RemoteEndPoint), job?.protocol);
    if (!tx) job = null;
    const method = playMethod(play.PlayMethod, tx);
    const videoMode = videoProcessing(tx, job, videoCopy);
    const audioMode = audioCopy ? 'Copy' : tx?.AudioCodec && tx.IsAudioDirect === false ? 'SW · CPU' : 'Unknown';
    const deviceVerified = !videoCopy && Number.isInteger(job?.gpuIndex) && job.gpuIndex >= 0;
    const gpu = deviceVerified ? `GPU ${job.gpuIndex}` : null;
    const model = job?.gpuName?.replace(/-PCIE-/i, ' · ').replace(/^Tesla /, '');
    const inputVideo = joinInfo(
        resolution(video?.Width || source.Width || item.Width, video?.Height || source.Height || item.Height),
        codec(video?.Codec),
        signal(video)
    );
    const outputVideo = videoCopy
        ? 'Unchanged'
        : tx?.VideoCodec
          ? joinInfo(resolution(tx.Width, tx.Height), codec(tx.VideoCodec), job?.outputSdr ? 'SDR' : null)
          : 'Not reported';
    const inputAudio = joinInfo(codec(audio?.Codec), audio?.ChannelLayout || channels(audio?.Channels));
    const outputAudio = audioCopy
        ? 'Unchanged'
        : tx?.AudioCodec
          ? joinInfo(codec(tx.AudioCodec), channels(tx.AudioChannels))
          : 'Not reported';
    const reasons = Array.isArray(tx?.TranscodeReasons) ? tx.TranscodeReasons : [];
    const target = rate(tx?.Bitrate);
    const delivered = direct && !target ? rate(source.Bitrate || (video?.BitRate || 0) + (audio?.BitRate || 0)) : '';
    const more = [
        ['Client', joinInfo(session.Client, session.ApplicationVersion)],
        [
            'Container',
            joinInfo(
                [source.Container?.split(',')[0]?.toUpperCase(), tx?.Container?.toUpperCase()]
                    .filter(Boolean)
                    .join(' → '),
                job?.hls ? 'HLS' : null
            )
        ],
        [
            'Source',
            joinInfo(
                video?.BitDepth ? `${video.BitDepth}-bit` : null,
                Number.isFinite(video?.AverageFrameRate) ? `${Number(video.AverageFrameRate.toFixed(2))} fps` : null,
                rate(video?.BitRate),
                audio?.BitRate ? `${rate(audio.BitRate)} audio` : null
            )
        ],
        [
            'Video decode',
            videoCopy
                ? null
                : job?.decoder === 'cuda'
                  ? 'HW · CUDA / NVDEC'
                  : job?.decoder === 'software'
                    ? 'SW · CPU'
                    : null
        ],
        ['Video encode', !videoCopy && job?.videoEncoder && job.videoEncoder !== 'copy' ? job.videoEncoder : null],
        ['Audio encode', !audioCopy && job?.audioEncoder && job.audioEncoder !== 'copy' ? job.audioEncoder : null],
        ['Processing', !videoCopy && job?.toneMapped ? 'HDR tone mapping' : null],
        ['Subtitles', sub ? joinInfo(codec(sub.Codec), sub.Language) : play.SubtitleStreamIndex === -1 ? 'Off' : null],
        [
            'Encoder',
            joinInfo(
                tx?.Framerate > 0 ? `${Math.round(tx.Framerate)} fps` : null,
                tx?.CompletionPercentage != null
                    ? `${Math.min(100, Math.round(tx.CompletionPercentage))}% encoded`
                    : null
            )
        ],
        [
            'Reason',
            reasons
                .filter((r) => r && r !== 'None')
                .map((r) =>
                    String(r)
                        .replace(/([a-z])([A-Z])/g, '$1 $2')
                        .replace(/Not Supported/g, 'unsupported')
                )
                .join(', ')
        ]
    ];
    return {
        method,
        connection: network,
        target,
        delivered,
        video: video || tx?.VideoCodec ? [inputVideo, outputVideo, videoMode] : null,
        audio: audio || tx?.AudioCodec ? [inputAudio, outputAudio, audioMode] : null,
        gpu: gpu ? joinInfo(gpu, model) : null,
        missingGpu: !gpu && !videoCopy && videoMode.startsWith('HW'),
        more: more.filter((pair) => pair[1])
    };
}
export function streamPanel(stream, expanded) {
    const d = stream.technical;
    const wrap = div(
        'ar-stream',
        div('ar-link', el('strong', '', d.method), text('', d.connection)),
        (d.target || d.delivered) &&
            div(
                'ar-target',
                text('', d.target ? 'Output bitrate' : 'Source bitrate'),
                el('strong', '', d.target || d.delivered)
            )
    );
    for (const [name, track] of [
        ['Video', d.video],
        ['Audio', d.audio]
    ]) {
        if (!track) continue;
        const [from, to, mode] = track;
        const label = mode.startsWith('HW') ? 'ar-hw' : mode.startsWith('SW') ? 'ar-sw' : '';
        wrap.append(
            div(
                'ar-track-row',
                div('ar-link', el('strong', '', name), text('ar-mode ' + label, mode)),
                div('ar-source', from),
                to !== 'Unchanged' && div('ar-output-format', text('ar-arrow', '→'), text('', to))
            )
        );
    }
    if (d.gpu) wrap.append(div('ar-gpu', d.gpu));
    else if (d.missingGpu) wrap.append(div('ar-unknown', 'No active GPU verified'));
    const details = el('details', 'ar-stream-more', el('summary', '', 'Stream details'));
    const facts = el('dl', '');
    for (const [k, v] of d.more) facts.append(el('dt', '', k), el('dd', '', v));
    details.append(facts);
    details.open = expanded.has(stream.key);
    details.addEventListener('toggle', () => {
        if (!details.isConnected) return;
        if (details.open) expanded.add(stream.key);
        else expanded.delete(stream.key);
    });
    wrap.append(details);
    return wrap;
}
export async function jobFacts(sessions) {
    const lookup = new Map();
    if (!sessions.some((s) => s.NowPlayingItem)) return lookup;
    const facts = await report('stream_details').catch(() => null);
    if (!Array.isArray(facts)) return lookup;
    for (const entry of facts) {
        if (!entry?.sessionId || !entry.itemId) continue;
        lookup.set(entry.sessionId + ':' + id(entry.itemId), {
            connection: entry.connection,
            protocol: entry.protocol,
            ...entry.encoder
        });
    }
    return lookup;
}
