using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AuroraAudioStudio.Models;

namespace AuroraAudioStudio.Services;

public static partial class ArtifactValidator
{
    public static readonly FrozenSet<string> SupportedAudioExtensions =
        new[] { ".wav", ".flac", ".mp3", ".m4a", ".ogg" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsSupportedAudioExtension(string? path)
        => !string.IsNullOrWhiteSpace(path) && SupportedAudioExtensions.Contains(Path.GetExtension(path));

    [GeneratedRegex(@"(?:\n[\t ]*){2,}")]
    private static partial Regex SubtitleBlockSplitRegex();

    [GeneratedRegex(@"^(\d{2,}):([0-5]\d):([0-5]\d)[,.](\d{3})$", RegexOptions.CultureInvariant)]
    private static partial Regex SubtitleTimeRegex();

    public static string CreateRunDirectory(string outputRoot, string group, string source)
    {
        var name = Path.GetFileNameWithoutExtension(source);
        name = string.Concat(name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        if (name.Length > 60) name = name[..60];
        var path = Path.Combine(outputRoot, group, $"{DateTime.Now:yyyyMMdd-HHmmss}-{name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    public static IReadOnlyList<string> Collect(string feature, string directory)
    {
        if (!Directory.Exists(directory)) throw new InvalidDataException("输出目录不存在，无法确认处理结果。请检查保存位置和任务日志。");
        var files = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => feature switch
            {
                "transcription" => Path.GetExtension(path).Equals(".mid", StringComparison.OrdinalIgnoreCase),
                "subtitles" => Path.GetExtension(path).Equals(".srt", StringComparison.OrdinalIgnoreCase),
                _ => SupportedAudioExtensions.Contains(Path.GetExtension(path))
            })
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (files.Length == 0) throw new InvalidDataException("引擎没有生成可用的成品文件。请查看任务日志。");
        foreach (var path in files) Validate(path);
        return files;
    }

    public static void Validate(string path) => Inspect(path);

    public static ArtifactInfo Inspect(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("成品文件不存在。", path);
        try
        {
            var result = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".wav" => ReadWave(path),
                ".flac" => ReadFlac(path),
                ".mp3" => ReadMp3(path),
                ".m4a" => ReadM4a(path),
                ".ogg" => ReadOgg(path),
                ".mid" or ".midi" => ReadMidi(path),
                ".srt" => ReadSubtitles(path),
                _ => throw new InvalidDataException("支持导入 WAV、FLAC、MP3、M4A、OGG、MIDI 和 SRT 成品。")
            };
            if (result.Format == "MIDI" && result.Notes == 0)
                throw new InvalidDataException("未识别出 MIDI 音符，请使用钢琴演奏或选择适合素材的扒谱模型。");
            return result with { Bytes = new FileInfo(path).Length };
        }
        catch (EndOfStreamException ex) { throw new InvalidDataException("成品文件的数据不完整。", ex); }
    }

    private static ArtifactInfo ReadWave(string path)
    {
        using var file = File.OpenRead(path);
        using var reader = new BinaryReader(file);
        if (file.Length < 44 || Encoding.ASCII.GetString(reader.ReadBytes(4)) != "RIFF") throw new InvalidDataException("WAV 文件头无效。");
        var riffEnd = 8L + reader.ReadUInt32();
        if (riffEnd < 44 || riffEnd > file.Length) throw new InvalidDataException("WAV 声明的数据长度无效。");
        if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "WAVE") throw new InvalidDataException("WAV 格式无效。");
        ushort encoding = 0, channels = 0, bits = 0, alignment = 0;
        uint rate = 0, byteRate = 0;
        var chunks = new List<uint>();
        while (file.Position + 8 <= riffEnd)
        {
            var id = Encoding.ASCII.GetString(reader.ReadBytes(4));
            var size = reader.ReadUInt32(); var end = file.Position + size;
            if (end > riffEnd) throw new InvalidDataException("WAV 音频数据不完整。");
            if (id == "fmt " && size >= 16)
            {
                encoding = reader.ReadUInt16(); channels = reader.ReadUInt16(); rate = reader.ReadUInt32();
                byteRate = reader.ReadUInt32(); alignment = reader.ReadUInt16(); bits = reader.ReadUInt16();
                // WAVEFORMATEXTENSIBLE stores valid bits separately from its byte-aligned container.
                // https://learn.microsoft.com/windows/win32/api/mmreg/ns-mmreg-waveformatextensible
                if (encoding == 65534)
                {
                    if (size < 40 || reader.ReadUInt16() < 22) throw new InvalidDataException("WAV 扩展格式不完整。");
                    var validBits = reader.ReadUInt16(); reader.ReadUInt32();
                    var subtype = new Guid(reader.ReadBytes(16));
                    encoding = subtype == new Guid("00000001-0000-0010-8000-00aa00389b71") ? (ushort)1
                        : subtype == new Guid("00000003-0000-0010-8000-00aa00389b71") ? (ushort)3 : (ushort)0;
                    if (validBits == 0 || validBits > bits) throw new InvalidDataException("WAV 有效位深无效。");
                }
            }
            if (id == "data") chunks.Add(size);
            file.Position = Math.Min(riffEnd, end + (size & 1));
        }
        var supportedBits = encoding == 1 ? bits is 8 or 16 or 24 or 32 : encoding == 3 && bits is 32 or 64;
        if (!supportedBits || channels == 0 || rate == 0 || rate > int.MaxValue || alignment != channels * (bits / 8)
            || byteRate != (long)rate * alignment || chunks.Count == 0 || chunks.Sum(x => (long)x) == 0
            || chunks.Any(size => size % alignment != 0))
            throw new InvalidDataException("WAV 格式、采样帧或音频长度无效。");
        return new("WAV", DurationSeconds: chunks.Sum(x => (long)x) / (double)byteRate, SampleRate: checked((int)rate), Channels: channels);
    }

    private static ArtifactInfo ReadFlac(string path)
    {
        using var file = File.OpenRead(path);
        Span<byte> header = stackalloc byte[42];
        if (file.Length < 42 || file.Read(header) != 42) throw new InvalidDataException("FLAC 文件头不完整。");
        if (header[0] != (byte)'f' || header[1] != (byte)'L' || header[2] != (byte)'a' || header[3] != (byte)'C')
            throw new InvalidDataException("FLAC 文件头无效。");
        var lastBlock = (header[4] & 0x80) != 0;
        var blockType = header[4] & 0x7F;
        var blockLength = (header[5] << 16) | (header[6] << 8) | header[7];
        if (blockType != 0 || blockLength != 34) throw new InvalidDataException("FLAC STREAMINFO 块无效。");
        // STREAMINFO starts at offset 8; bytes 18..25 hold: 20-bit sampleRate | 3-bit channels-1 | 5-bit bps-1 | 36-bit totalSamples.
        var packed = BinaryPrimitives.ReadUInt64BigEndian(header.Slice(18, 8));
        var sampleRate = (int)(packed >> 44);
        var channels = (int)((packed >> 41) & 0x7) + 1;
        var totalSamples = packed & 0xFFFFFFFFFUL;
        if (sampleRate <= 0 || channels <= 0)
            throw new InvalidDataException("FLAC 音频参数无效。");
        // Walk remaining metadata blocks to verify the first FLAC audio frame sync code (0xFFF8..0xFFF9).
        Span<byte> metaHdr = stackalloc byte[4];
        var blocksVisited = 1;
        while (!lastBlock)
        {
            if (++blocksVisited > 256 || file.Position + 4 > file.Length || file.Read(metaHdr) != 4)
                throw new InvalidDataException("FLAC 元数据块不完整。");
            lastBlock = (metaHdr[0] & 0x80) != 0;
            var metaType = metaHdr[0] & 0x7F;
            if (metaType == 127) throw new InvalidDataException("FLAC 元数据块类型无效。");
            var metaLen = (metaHdr[1] << 16) | (metaHdr[2] << 8) | metaHdr[3];
            if (file.Position + metaLen > file.Length) throw new InvalidDataException("FLAC 元数据块被截断。");
            file.Position += metaLen;
        }
        // Verify first FLAC audio frame: RFC 9639 frame header + CRC-8 + valid subframe header + frame CRC-16.
        var frameStart = file.Position;
        var remaining = file.Length - frameStart;
        if (remaining < 10)
            throw new InvalidDataException("FLAC 缺少有效音频帧。");
        var scanLen = (int)Math.Min(1024 * 1024, remaining);
        var frameBuf = new byte[scanLen];
        var got = ReadAtMost(file, frameBuf);
        if (got < 10 || !TryValidateFlacFrameHeader(frameBuf.AsSpan(0, got), out var hdrLen, out _)
            || hdrLen >= got || !IsValidFlacSubframeHeader(frameBuf[hdrLen]))
            throw new InvalidDataException("FLAC 缺少有效音频帧。");
        if (!VerifyFirstFlacFrameCrc16(frameBuf.AsSpan(0, got), hdrLen, isWholeRemaining: frameStart + got == file.Length))
            throw new InvalidDataException("FLAC 音频帧校验失败。");
        // RFC 9639 allows totalSamples == 0 for streaming/unknown-length FLAC files.
        double? duration = totalSamples > 0 ? totalSamples / (double)sampleRate : null;
        return new("FLAC", DurationSeconds: duration, SampleRate: sampleRate, Channels: channels);
    }

    private static int ReadAtMost(FileStream file, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = file.Read(buffer, total, buffer.Length - total);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }

    private static bool TryValidateFlacFrameHeader(ReadOnlySpan<byte> buf, out int headerLen, out int blockSize)
    {
        headerLen = 0;
        blockSize = 0;
        if (buf.Length < 6) return false;
        if (buf[0] != 0xFF || (buf[1] & 0xFE) != 0xF8) return false;
        var blockCode = buf[2] >> 4;
        var rateCode = buf[2] & 0x0F;
        var chanCode = buf[3] >> 4;
        var sizeCode = (buf[3] >> 1) & 0x07;
        // RFC 9639 Table 10: sample size code 3 is reserved; code 7 is valid 32-bit PCM.
        if (blockCode == 0 || rateCode == 15 || chanCode > 10 || sizeCode == 3 || (buf[3] & 0x01) != 0)
            return false;
        // Parse UTF-8-like coded frame/sample number starting at byte 4 (1..7 bytes).
        var lead = buf[4];
        int utf8Len;
        if ((lead & 0x80) == 0) utf8Len = 1;
        else if ((lead & 0xE0) == 0xC0) utf8Len = 2;
        else if ((lead & 0xF0) == 0xE0) utf8Len = 3;
        else if ((lead & 0xF8) == 0xF0) utf8Len = 4;
        else if ((lead & 0xFC) == 0xF8) utf8Len = 5;
        else if ((lead & 0xFE) == 0xFC) utf8Len = 6;
        else if (lead == 0xFE) utf8Len = 7;
        else return false;
        var pos = 4 + utf8Len;
        if (pos > buf.Length) return false;
        for (var i = 5; i < pos; i++)
        {
            if ((buf[i] & 0xC0) != 0x80) return false;
        }
        if (blockCode == 6)
        {
            if (pos + 1 > buf.Length) return false;
            blockSize = buf[pos] + 1;
            pos += 1;
        }
        else if (blockCode == 7)
        {
            if (pos + 2 > buf.Length) return false;
            blockSize = BinaryPrimitives.ReadUInt16BigEndian(buf.Slice(pos, 2)) + 1;
            pos += 2;
        }
        else
        {
            blockSize = blockCode == 1 ? 192 : blockCode <= 5 ? 576 << (blockCode - 2) : 256 << (blockCode - 8);
        }
        if (rateCode == 12) pos += 1;
        else if (rateCode is 13 or 14) pos += 2;
        if (pos + 1 > buf.Length) return false;
        if (ComputeFlacCrc8(buf[..pos]) != buf[pos]) return false;
        headerLen = pos + 1;
        return true;
    }

    private static bool IsValidFlacSubframeHeader(byte sf)
    {
        if ((sf & 0x80) != 0) return false; // RFC 9639 §9.2 mandatory zero padding bit
        var sfType = (sf >> 1) & 0x3F;
        return sfType is 0 or 1 || (sfType >= 8 && sfType <= 12) || sfType >= 32;
    }

    private static byte ComputeFlacCrc8(ReadOnlySpan<byte> data)
    {
        byte crc = 0;
        for (var i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (var b = 0; b < 8; b++)
                crc = (crc & 0x80) != 0 ? (byte)((crc << 1) ^ 0x07) : (byte)(crc << 1);
        }
        return crc;
    }

    private static ushort UpdateFlacCrc16(ushort crc, byte b)
    {
        crc ^= (ushort)(b << 8);
        for (var i = 0; i < 8; i++)
            crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x8005) : (ushort)(crc << 1);
        return crc;
    }

    private static bool VerifyFirstFlacFrameCrc16(ReadOnlySpan<byte> data, int hdrLen, bool isWholeRemaining)
    {
        var minPayloadEnd = hdrLen + 2; // >= 1 byte subframe header + >= 1 byte subframe data
        if (data.Length < minPayloadEnd + 2) return false;
        ushort crc = 0;
        for (var i = 0; i < minPayloadEnd; i++) crc = UpdateFlacCrc16(crc, data[i]);
        for (var pos = minPayloadEnd; pos <= data.Length - 2; pos++)
        {
            var stored = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2));
            if (crc == stored)
            {
                if (isWholeRemaining && pos == data.Length - 2) return true;
                var nextStart = pos + 2;
                if (nextStart + 7 <= data.Length
                    && data[nextStart] == 0xFF && (data[nextStart + 1] & 0xFE) == 0xF8
                    && TryValidateFlacFrameHeader(data[nextStart..], out var nextHdrLen, out _)
                    && nextStart + nextHdrLen < data.Length
                    && IsValidFlacSubframeHeader(data[nextStart + nextHdrLen]))
                    return true;
            }
            if (pos < data.Length - 2) crc = UpdateFlacCrc16(crc, data[pos]);
        }
        return false;
    }

    private static readonly int[] Mpeg1Layer3Bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0];
    private static readonly int[] Mpeg2Layer3Bitrates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0];
    private static readonly int[] Mpeg1SampleRates = [44100, 48000, 32000, 0];
    private static readonly int[] Mpeg2SampleRates = [22050, 24000, 16000, 0];
    private static readonly int[] Mpeg25SampleRates = [11025, 12000, 8000, 0];

    private static ArtifactInfo ReadMp3(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length < 4) throw new InvalidDataException("MP3 文件数据不完整。");
        long audioStart = 0;
        Span<byte> id3 = stackalloc byte[10];
        if (file.Length >= 10 && file.Read(id3) == 10 && id3[0] == (byte)'I' && id3[1] == (byte)'D' && id3[2] == (byte)'3')
        {
            if ((id3[6] & 0x80) != 0 || (id3[7] & 0x80) != 0 || (id3[8] & 0x80) != 0 || (id3[9] & 0x80) != 0)
                throw new InvalidDataException("MP3 ID3v2 标签长度无效。");
            var tagSize = ((id3[6] & 0x7F) << 21) | ((id3[7] & 0x7F) << 14) | ((id3[8] & 0x7F) << 7) | (id3[9] & 0x7F);
            var hasFooter = (id3[5] & 0x10) != 0;
            audioStart = 10L + tagSize + (hasFooter ? 10L : 0L);
            if (audioStart >= file.Length) throw new InvalidDataException("MP3 缺少有效音频帧。");
        }
        file.Position = audioStart;
        var scanLen = (int)Math.Min(65536, file.Length - audioStart);
        var buf = new byte[scanLen];
        var read = file.Read(buf, 0, scanLen);
        for (var i = 0; i + 4 <= read; i++)
        {
            if (!TryParseMp3FrameHeader(buf, i, out var versionBits, out var bitrateKbps, out var sampleRate, out var channels, out var samplesPerFrame, out var frameLength))
                continue;
            if (frameLength < 4 || audioStart + i + frameLength > file.Length) continue;
            var secondFramePos = audioStart + i + frameLength;
            var trailingBytes = file.Length - secondFramePos;
            if (trailingBytes > 0)
            {
                // Allow only an ID3v1 (128B "TAG") or APEv2 ("APETAGEX") footer after a single-frame MP3;
                // otherwise require a complete matching second MPEG Layer III frame (even beyond the initial 64 KB window).
                if (trailingBytes < 4) continue;
                var nextHdr = new byte[8];
                file.Position = secondFramePos;
                var nextGot = file.Read(nextHdr, 0, (int)Math.Min(8, trailingBytes));
                var isId3v1 = trailingBytes == 128 && nextGot >= 3 && nextHdr[0] == (byte)'T' && nextHdr[1] == (byte)'A' && nextHdr[2] == (byte)'G';
                var isApeTag = nextGot == 8 && Encoding.ASCII.GetString(nextHdr) == "APETAGEX";
                if (!isId3v1 && !isApeTag)
                {
                    if (nextGot < 4 || !TryParseMp3FrameHeader(nextHdr, 0, out var v2, out _, out var r2, out _, out _, out var nextLen))
                        continue;
                    if (v2 != versionBits || r2 != sampleRate || secondFramePos + nextLen > file.Length)
                        continue;
                }
            }
            var payloadBytes = file.Length - (audioStart + i);
            // Check optional Xing/Info VBR metadata header (accounting for optional 2-byte CRC).
            double? duration = null;
            var crcBytes = (buf[i + 1] & 0x1) == 0 ? 2 : 0;
            var sideInfo = versionBits == 3 ? (channels == 1 ? 17 : 32) : (channels == 1 ? 9 : 17);
            var xingOffset = i + 4 + crcBytes + sideInfo;
            var isXingMetaFrame = xingOffset + 12 <= read
                && ((buf[xingOffset] == (byte)'X' && buf[xingOffset + 1] == (byte)'i' && buf[xingOffset + 2] == (byte)'n' && buf[xingOffset + 3] == (byte)'g')
                    || (buf[xingOffset] == (byte)'I' && buf[xingOffset + 1] == (byte)'n' && buf[xingOffset + 2] == (byte)'f' && buf[xingOffset + 3] == (byte)'o'));
            if (isXingMetaFrame)
            {
                // A Xing/Info header frame carries metadata only, not audio; require at least one following valid MPEG Layer III frame.
                if (trailingBytes < 4) continue;
                var nextHdrCheck = new byte[4];
                file.Position = secondFramePos;
                if (file.Read(nextHdrCheck, 0, 4) != 4
                    || !TryParseMp3FrameHeader(nextHdrCheck, 0, out var xv2, out _, out var xr2, out _, out _, out var xNextLen)
                    || xv2 != versionBits || xr2 != sampleRate || secondFramePos + xNextLen > file.Length)
                    continue;
                var flags = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(xingOffset + 4, 4));
                if ((flags & 0x1) != 0)
                {
                    var frames = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(xingOffset + 8, 4));
                    var xingSec = frames * (double)samplesPerFrame / sampleRate;
                    var minBitrateKbps = versionBits == 3 ? 32 : 8;
                    var maxBitrateBps = versionBits == 3 ? 320_000.0 : 160_000.0;
                    var minFrameLen = Math.Max(4, (versionBits == 3 ? 144000 : 72000) * minBitrateKbps / sampleRate);
                    var avgBps = xingSec > 0 ? payloadBytes * 8.0 / xingSec : 0;
                    // Guard against forged/stale Xing frame counts violating MPEG physical minimum frame size or max bitrate.
                    if (frames > 0 && payloadBytes >= (long)frames * minFrameLen && avgBps <= maxBitrateBps * 1.1)
                        duration = xingSec;
                }
            }
            duration ??= Math.Max(0.01, payloadBytes * 8.0 / (bitrateKbps * 1000.0));
            return new("MP3", DurationSeconds: duration, SampleRate: sampleRate, Channels: channels);
        }
        throw new InvalidDataException("MP3 文件头无效或缺少音频帧。");
    }

    private static bool TryParseMp3FrameHeader(byte[] buf, int offset, out int versionBits, out int bitrateKbps, out int sampleRate, out int channels, out int samplesPerFrame, out int frameLength)
    {
        versionBits = bitrateKbps = sampleRate = channels = samplesPerFrame = frameLength = 0;
        if (buf[offset] != 0xFF || (buf[offset + 1] & 0xE0) != 0xE0) return false;
        versionBits = (buf[offset + 1] >> 3) & 0x3;
        var layerBits = (buf[offset + 1] >> 1) & 0x3;
        var bitrateIdx = (buf[offset + 2] >> 4) & 0xF;
        var sampleRateIdx = (buf[offset + 2] >> 2) & 0x3;
        var padding = (buf[offset + 2] >> 1) & 0x1;
        // Require MPEG Layer III (layerBits == 1); reject reserved version/bitrate/sampleRate.
        if (versionBits == 1 || layerBits != 1 || bitrateIdx is 0 or 15 || sampleRateIdx == 3) return false;
        sampleRate = versionBits switch { 3 => Mpeg1SampleRates[sampleRateIdx], 2 => Mpeg2SampleRates[sampleRateIdx], _ => Mpeg25SampleRates[sampleRateIdx] };
        bitrateKbps = versionBits == 3 ? Mpeg1Layer3Bitrates[bitrateIdx] : Mpeg2Layer3Bitrates[bitrateIdx];
        if (sampleRate <= 0 || bitrateKbps <= 0) return false;
        channels = ((buf[offset + 3] >> 6) & 0x3) == 3 ? 1 : 2;
        samplesPerFrame = versionBits == 3 ? 1152 : 576;
        frameLength = (versionBits == 3 ? 144000 : 72000) * bitrateKbps / sampleRate + padding;
        return frameLength >= 4;
    }

    private static ArtifactInfo ReadM4a(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length < 24) throw new InvalidDataException("M4A 文件数据不完整。");
        var hasFtyp = false;
        var mdatRanges = new List<(long Start, long End)>();
        var moovRanges = new List<(long Start, long End)>();
        var boxesVisited = 0;
        while (file.Position + 8 <= file.Length && boxesVisited++ < 128)
        {
            if (!TryReadIsoBoxHeader(file, file.Length, out var type, out var payloadStart, out var boxEnd))
                throw new InvalidDataException("M4A 盒结构无效。");
            if (boxesVisited == 1 && type != "ftyp") throw new InvalidDataException("M4A 文件头无效。");
            if (type == "ftyp") hasFtyp = true;
            else if (type == "mdat" && boxEnd > payloadStart) mdatRanges.Add((payloadStart, boxEnd));
            else if (type == "moov") moovRanges.Add((payloadStart, boxEnd));
            file.Position = boxEnd;
        }
        if (!hasFtyp || mdatRanges.Count == 0 || moovRanges.Count == 0)
            throw new InvalidDataException("M4A 容器缺少有效的音频轨或媒体数据。");
        ulong totalMdatBytes = 0;
        foreach (var r in mdatRanges) totalMdatBytes += (ulong)(r.End - r.Start);
        foreach (var (moovStart, moovEnd) in moovRanges)
        {
            if (MoovContainsAudioTrack(file, moovStart, moovEnd, mdatRanges, totalMdatBytes, out var sampleRate, out var channels))
                return new("M4A", SampleRate: sampleRate ?? 0, Channels: channels ?? 0);
        }
        throw new InvalidDataException("M4A 容器缺少有效的音频轨或媒体数据。");
    }

    private static bool TryReadIsoBoxHeader(FileStream file, long containerEnd, out string type, out long payloadStart, out long boxEnd)
    {
        type = ""; payloadStart = 0; boxEnd = 0;
        var start = file.Position;
        if (start + 8 > containerEnd) return false;
        Span<byte> box = stackalloc byte[16];
        if (file.Read(box[..8]) != 8) return false;
        ulong size = BinaryPrimitives.ReadUInt32BigEndian(box[..4]);
        type = Encoding.ASCII.GetString(box.Slice(4, 4));
        var headerBytes = 8L;
        if (size == 1)
        {
            if (start + 16 > containerEnd || file.Read(box.Slice(8, 8)) != 8) return false;
            size = BinaryPrimitives.ReadUInt64BigEndian(box.Slice(8, 8));
            if (size < 16) return false;
            headerBytes = 16;
        }
        else if (size == 0) size = (ulong)(containerEnd - start);
        else if (size < 8) return false;
        if (size > (ulong)(containerEnd - start)) return false;
        payloadStart = start + headerBytes;
        boxEnd = start + (long)size;
        return true;
    }

    private static bool MoovContainsAudioTrack(FileStream file, long moovStart, long moovEnd, IReadOnlyList<(long Start, long End)> mdatRanges, ulong totalMdatBytes, out int? sampleRate, out int? channels)
    {
        sampleRate = null; channels = null;
        file.Position = moovStart;
        var count = 0;
        while (file.Position + 8 <= moovEnd && count++ < 128)
        {
            if (!TryReadIsoBoxHeader(file, moovEnd, out var type, out var payloadStart, out var boxEnd)) return false;
            if (type == "trak" && TrakIsAudio(file, payloadStart, boxEnd, mdatRanges, totalMdatBytes, out sampleRate, out channels)) return true;
            file.Position = boxEnd;
        }
        return false;
    }

    private static bool TrakIsAudio(FileStream file, long trakStart, long trakEnd, IReadOnlyList<(long Start, long End)> mdatRanges, ulong totalMdatBytes, out int? sampleRate, out int? channels)
    {
        sampleRate = null; channels = null;
        file.Position = trakStart;
        var count = 0;
        while (file.Position + 8 <= trakEnd && count++ < 64)
        {
            if (!TryReadIsoBoxHeader(file, trakEnd, out var type, out var payloadStart, out var boxEnd)) return false;
            if (type == "mdia" && MdiaIsAudio(file, payloadStart, boxEnd, mdatRanges, totalMdatBytes, out sampleRate, out channels)) return true;
            file.Position = boxEnd;
        }
        return false;
    }

    private static bool MdiaIsAudio(FileStream file, long mdiaStart, long mdiaEnd, IReadOnlyList<(long Start, long End)> mdatRanges, ulong totalMdatBytes, out int? sampleRate, out int? channels)
    {
        sampleRate = null; channels = null;
        file.Position = mdiaStart;
        var hasSounHandler = false;
        var hasSampleTable = false;
        Span<byte> hdlr = stackalloc byte[4];
        var count = 0;
        while (file.Position + 8 <= mdiaEnd && count++ < 64)
        {
            if (!TryReadIsoBoxHeader(file, mdiaEnd, out var type, out var payloadStart, out var boxEnd)) return false;
            if (type == "hdlr" && boxEnd - payloadStart >= 12)
            {
                file.Position = payloadStart + 8; // version/flags (4) + pre_defined (4) + handler_type (4)
                if (file.Read(hdlr) == 4 && hdlr[0] == (byte)'s' && hdlr[1] == (byte)'o' && hdlr[2] == (byte)'u' && hdlr[3] == (byte)'n')
                    hasSounHandler = true;
            }
            else if (type == "minf")
            {
                if (MinfHasValidAudioSampleTable(file, payloadStart, boxEnd, mdatRanges, totalMdatBytes, out sampleRate, out channels))
                    hasSampleTable = true;
            }
            file.Position = boxEnd;
        }
        return hasSounHandler && hasSampleTable;
    }

    private static bool MinfHasValidAudioSampleTable(FileStream file, long minfStart, long minfEnd, IReadOnlyList<(long Start, long End)> mdatRanges, ulong totalMdatBytes, out int? sampleRate, out int? channels)
    {
        sampleRate = null; channels = null;
        file.Position = minfStart;
        Span<byte> stsdBuf = stackalloc byte[44];
        var count = 0;
        while (file.Position + 8 <= minfEnd && count++ < 64)
        {
            if (!TryReadIsoBoxHeader(file, minfEnd, out var type, out var payloadStart, out var boxEnd)) return false;
            if (type == "stbl")
            {
                file.Position = payloadStart;
                var hasValidAudioEntry = false;
                (long Start, long End)? stszSpan = null;
                (long Start, long End)? stscSpan = null;
                (long Start, long End, bool IsCo64)? stcoSpan = null;
                var stblCount = 0;
                while (file.Position + 8 <= boxEnd && stblCount++ < 64)
                {
                    if (!TryReadIsoBoxHeader(file, boxEnd, out var stType, out var stPayload, out var stEnd)) return false;
                    var stPayloadLen = stEnd - stPayload;
                    if (stType == "stsd" && stPayloadLen >= 44)
                    {
                        // version/flags (4) + entry_count (4) + AudioSampleEntry (36B)
                        file.Position = stPayload;
                        if (file.Read(stsdBuf) == 44)
                        {
                            var entryCount = BinaryPrimitives.ReadUInt32BigEndian(stsdBuf.Slice(4, 4));
                            var entrySize = BinaryPrimitives.ReadUInt32BigEndian(stsdBuf.Slice(8, 4));
                            var validFourCc = stsdBuf[12] >= 0x21 && stsdBuf[12] <= 0x7E
                                && stsdBuf[13] >= 0x20 && stsdBuf[13] <= 0x7E
                                && stsdBuf[14] >= 0x20 && stsdBuf[14] <= 0x7E
                                && stsdBuf[15] >= 0x20 && stsdBuf[15] <= 0x7E;
                            var ch = BinaryPrimitives.ReadUInt16BigEndian(stsdBuf.Slice(32, 2));
                            var sr = BinaryPrimitives.ReadUInt32BigEndian(stsdBuf.Slice(40, 4)) >> 16;
                            if (entryCount >= 1 && entrySize >= 36 && stPayload + 8 + entrySize <= stEnd
                                && validFourCc && ch >= 1 && ch <= 64 && sr >= 1000 && sr <= 768000)
                            {
                                hasValidAudioEntry = true;
                                channels = ch;
                                sampleRate = (int)sr;
                            }
                        }
                    }
                    else if (stType == "stsz" && stPayloadLen >= 12) stszSpan = (stPayload, stEnd);
                    else if (stType == "stsc" && stPayloadLen >= 8) stscSpan = (stPayload, stEnd);
                    else if ((stType == "stco" || stType == "co64") && stPayloadLen >= 8) stcoSpan = (stPayload, stEnd, stType == "co64");
                    file.Position = stEnd;
                }
                if (hasValidAudioEntry && stszSpan is { } sz && stscSpan is { } sc && stcoSpan is { } co
                    && ValidateM4aSampleChunks(file, sz.Start, sz.End, sc.Start, sc.End, co.Start, co.End, co.IsCo64, mdatRanges, totalMdatBytes))
                    return true;
            }
            file.Position = boxEnd;
        }
        return false;
    }

    private static bool ValidateM4aSampleChunks(
        FileStream file,
        long stszStart, long stszEnd,
        long stscStart, long stscEnd,
        long stcoStart, long stcoEnd, bool isCo64,
        IReadOnlyList<(long Start, long End)> mdatRanges, ulong totalMdatBytes)
    {
        Span<byte> hdr = stackalloc byte[12];
        // 1. Parse stsc (sample-to-chunk runs).
        file.Position = stscStart;
        if (file.Read(hdr[..8]) != 8) return false;
        var stscCount = BinaryPrimitives.ReadUInt32BigEndian(hdr.Slice(4, 4));
        if (stscCount == 0 || stscCount > 65536 || (ulong)(stscEnd - stscStart - 8) < (ulong)stscCount * 12UL) return false;
        var stscRaw = new byte[stscCount * 12];
        if (ReadAtMost(file, stscRaw) != stscRaw.Length) return false;
        var stsc = new (uint FirstChunk, uint SamplesPerChunk)[stscCount];
        uint prevFirstChunk = 0;
        for (var i = 0; i < stscCount; i++)
        {
            var fc = BinaryPrimitives.ReadUInt32BigEndian(stscRaw.AsSpan(i * 12, 4));
            var spc = BinaryPrimitives.ReadUInt32BigEndian(stscRaw.AsSpan(i * 12 + 4, 4));
            if (i == 0 && fc != 1) return false;
            if (fc <= prevFirstChunk || spc == 0) return false;
            prevFirstChunk = fc;
            stsc[i] = (fc, spc);
        }

        // 2. Parse stsz (sample sizes).
        file.Position = stszStart;
        if (file.Read(hdr) != 12) return false;
        var fixedSize = BinaryPrimitives.ReadUInt32BigEndian(hdr.Slice(4, 4));
        var sampleCount = BinaryPrimitives.ReadUInt32BigEndian(hdr.Slice(8, 4));
        if (sampleCount == 0 || sampleCount > 5_000_000) return false;
        uint[]? varSizes = null;
        if (fixedSize == 0)
        {
            if ((ulong)(stszEnd - stszStart - 12) < (ulong)sampleCount * 4UL) return false;
            var szRaw = new byte[sampleCount * 4];
            if (ReadAtMost(file, szRaw) != szRaw.Length) return false;
            varSizes = new uint[sampleCount];
            for (var i = 0; i < sampleCount; i++)
                varSizes[i] = BinaryPrimitives.ReadUInt32BigEndian(szRaw.AsSpan(i * 4, 4));
        }

        // 3. Parse stco/co64 (chunk offsets) and validate EVERY chunk's full sample byte span lies inside mdat.
        file.Position = stcoStart;
        if (file.Read(hdr[..8]) != 8) return false;
        var chunkCount = BinaryPrimitives.ReadUInt32BigEndian(hdr.Slice(4, 4));
        var offSize = isCo64 ? 8UL : 4UL;
        if (chunkCount == 0 || chunkCount > 2_000_000 || (ulong)(stcoEnd - stcoStart - 8) < (ulong)chunkCount * offSize) return false;
        var coRaw = new byte[chunkCount * (isCo64 ? 8 : 4)];
        if (ReadAtMost(file, coRaw) != coRaw.Length) return false;

        var stscIdx = 0;
        uint sampleCursor = 0;
        ulong totalMappedBytes = 0;
        for (uint c = 0; c < chunkCount; c++)
        {
            var chunkNum = c + 1;
            while (stscIdx + 1 < stsc.Length && chunkNum >= stsc[stscIdx + 1].FirstChunk) stscIdx++;
            var spc = stsc[stscIdx].SamplesPerChunk;
            if (sampleCursor >= sampleCount) return false;
            var take = (uint)Math.Min(spc, sampleCount - sampleCursor);
            if (c < chunkCount - 1 && take < spc) return false;
            ulong chunkBytes = 0;
            if (fixedSize > 0)
            {
                chunkBytes = (ulong)fixedSize * take;
            }
            else
            {
                for (uint s = 0; s < take; s++) chunkBytes += varSizes![sampleCursor + s];
            }
            sampleCursor += take;
            totalMappedBytes += chunkBytes;
            if (totalMappedBytes > totalMdatBytes) return false;
            var chunkOff = isCo64
                ? (long)BinaryPrimitives.ReadUInt64BigEndian(coRaw.AsSpan((int)(c * 8), 8))
                : BinaryPrimitives.ReadUInt32BigEndian(coRaw.AsSpan((int)(c * 4), 4));
            if (chunkBytes > 0 && !OffsetFitsInMdat(chunkOff, chunkBytes, mdatRanges)) return false;
        }
        return sampleCursor == sampleCount && totalMappedBytes > 0;
    }

    private static bool OffsetFitsInMdat(long offset, ulong requiredBytes, IReadOnlyList<(long Start, long End)> mdatRanges)
    {
        for (var i = 0; i < mdatRanges.Count; i++)
        {
            if (offset >= mdatRanges[i].Start && offset < mdatRanges[i].End
                && (ulong)(mdatRanges[i].End - offset) >= requiredBytes)
                return true;
        }
        return false;
    }

    private static ArtifactInfo ReadOgg(string path)
    {
        using var file = File.OpenRead(path);
        if (!TryReadOggPageFull(file, out var bosHeader, out var bosSegments, out var bosBody))
            throw new InvalidDataException("OGG 文件头无效或不完整。");
        if ((bosHeader[5] & 0x02) == 0 || (bosHeader[5] & 0x01) != 0)
            throw new InvalidDataException("OGG 缺少起始识别页。");
        var bosSerial = BinaryPrimitives.ReadUInt32LittleEndian(bosHeader.AsSpan(14, 4));

        // Reassemble logical packets for bosSerial using Ogg lacing tables across pages.
        var packets = new List<(byte[] Prefix, int TotalLength, long Granule)>();
        var currentPrefix = new List<byte>(64);
        var currentLen = 0;

        void ProcessPage(byte[] hdr, byte[] segs, byte[] body)
        {
            var continued = (hdr[5] & 0x01) != 0;
            if (continued != (currentLen > 0))
                throw new InvalidDataException("OGG 分包续接标志损坏。");
            var granule = BinaryPrimitives.ReadInt64LittleEndian(hdr.AsSpan(6, 8));
            var offset = 0;
            for (var i = 0; i < segs.Length; i++)
            {
                var segLen = segs[i];
                if (segLen > 0)
                {
                    var take = Math.Min(segLen, 64 - currentPrefix.Count);
                    for (var j = 0; j < take; j++) currentPrefix.Add(body[offset + j]);
                    offset += segLen;
                    currentLen += segLen;
                }
                if (segLen < 255)
                {
                    packets.Add((currentPrefix.ToArray(), currentLen, granule));
                    currentPrefix.Clear();
                    currentLen = 0;
                }
            }
        }

        ProcessPage(bosHeader, bosSegments, bosBody);
        if (packets.Count == 0)
            throw new InvalidDataException("OGG 识别头包不完整。");

        var p0 = packets[0].Prefix;
        int sampleRate;
        int channels;
        bool isVorbis;
        if (packets[0].TotalLength >= 30 && p0.Length >= 16 && p0[0] == 1 && Encoding.ASCII.GetString(p0, 1, 6) == "vorbis")
        {
            channels = p0[11];
            sampleRate = BinaryPrimitives.ReadInt32LittleEndian(p0.AsSpan(12, 4));
            if (channels <= 0 || sampleRate <= 0) throw new InvalidDataException("OGG Vorbis 音频参数无效。");
            isVorbis = true;
        }
        else if (packets[0].TotalLength >= 19 && p0.Length >= 19 && Encoding.ASCII.GetString(p0, 0, 8) == "OpusHead" && (p0[8] & 0xF0) == 0)
        {
            channels = p0[9];
            sampleRate = 48000;
            if (channels <= 0) throw new InvalidDataException("OGG Opus 声道参数无效。");
            isVorbis = false;
        }
        else
        {
            throw new InvalidDataException("OGG 不包含受支持的 Vorbis 或 Opus 音频流。");
        }

        var pagesScanned = 1;
        while (file.Position < file.Length && pagesScanned++ < 128 && packets.Count < 16)
        {
            if (!TryReadOggPageFull(file, out var hdr, out var segs, out var body)) break;
            var serial = BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(14, 4));
            if (serial != bosSerial) continue;
            ProcessPage(hdr, segs, body);
        }

        if (isVorbis)
        {
            // Vorbis I spec §4.2: packet 0 = id (\x01vorbis), packet 1 = comment (\x03vorbis), packet 2 = setup (\x05vorbis), packet >= 3 = audio ((b0 & 1) == 0).
            if (packets.Count < 4) throw new InvalidDataException("OGG Vorbis 缺少必需的头包或音频数据包。");
            var p1 = packets[1].Prefix;
            var p2 = packets[2].Prefix;
            if (p1.Length < 7 || p1[0] != 3 || Encoding.ASCII.GetString(p1, 1, 6) != "vorbis"
                || p2.Length < 7 || p2[0] != 5 || Encoding.ASCII.GetString(p2, 1, 6) != "vorbis")
                throw new InvalidDataException("OGG Vorbis 注释头或配置头无效。");
            var hasAudioPacket = false;
            for (var i = 3; i < packets.Count; i++)
            {
                if (packets[i].TotalLength > 0 && packets[i].Prefix.Length > 0
                    && (packets[i].Prefix[0] & 0x01) == 0 && packets[i].Granule > 0)
                {
                    hasAudioPacket = true;
                    break;
                }
            }
            if (!hasAudioPacket) throw new InvalidDataException("OGG Vorbis 缺少有效音频数据包。");
        }
        else
        {
            // RFC 7845: packet 0 = OpusHead, packet 1 = OpusTags, packet >= 2 = audio packets with positive granule.
            if (packets.Count < 3) throw new InvalidDataException("OGG Opus 缺少必需的标签头或音频数据包。");
            var p1 = packets[1].Prefix;
            if (p1.Length < 8 || Encoding.ASCII.GetString(p1, 0, 8) != "OpusTags")
                throw new InvalidDataException("OGG Opus 缺少有效 OpusTags 头包。");
            var hasAudioPacket = false;
            for (var i = 2; i < packets.Count; i++)
            {
                if (packets[i].TotalLength > 0 && packets[i].Granule > 0)
                {
                    hasAudioPacket = true;
                    break;
                }
            }
            if (!hasAudioPacket) throw new InvalidDataException("OGG Opus 缺少有效音频数据包。");
        }
        return new("OGG", SampleRate: sampleRate, Channels: channels);
    }

    private static bool TryReadOggPageFull(FileStream file, out byte[] header, out byte[] segments, out byte[] body)
    {
        header = new byte[27];
        segments = [];
        body = [];
        if (file.Position + 27 > file.Length || file.Read(header, 0, 27) != 27) return false;
        if (header[0] != (byte)'O' || header[1] != (byte)'g' || header[2] != (byte)'g' || header[3] != (byte)'S' || header[4] != 0)
            return false;
        var pageSegments = header[26];
        if (file.Position + pageSegments > file.Length) return false;
        segments = new byte[pageSegments];
        if (pageSegments > 0 && file.Read(segments, 0, pageSegments) != pageSegments) return false;
        var bodyLen = 0;
        for (var i = 0; i < pageSegments; i++) bodyLen += segments[i];
        if (bodyLen <= 0 || file.Position + bodyLen > file.Length) return false;
        body = new byte[bodyLen];
        if (ReadAtMost(file, body) != bodyLen) return false;
        return true;
    }

    public static int MidiNoteCount(string path) => Inspect(path).Notes;

    private static ArtifactInfo ReadMidi(string path)
    {
        using var file = File.OpenRead(path); using var reader = new BinaryReader(file);
        if (file.Length < 22 || Encoding.ASCII.GetString(reader.ReadBytes(4)) != "MThd") throw new InvalidDataException("MIDI 文件头无效。");
        var headerLength = BinaryPrimitives.ReadUInt32BigEndian(reader.ReadBytes(4));
        if (headerLength < 6 || headerLength > 1024 || headerLength + 8 > file.Length) throw new InvalidDataException("MIDI 文件头不完整。");
        var header = reader.ReadBytes((int)headerLength);
        var format = BinaryPrimitives.ReadUInt16BigEndian(header);
        var tracks = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2));
        var division = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4));
        var fps = -(sbyte)(division >> 8);
        if (format > 2 || tracks == 0 || format == 0 && tracks != 1 || division == 0
            || (division & 0x8000) != 0 && (fps is not (24 or 25 or 29 or 30) || (division & 255) == 0))
            throw new InvalidDataException("MIDI 格式、音轨数量或时间基准无效。");
        var notes = 0; var unclosed = 0; long lastTick = 0;
        var tempos = new List<(long Tick, int Tempo)>();
        var independentDuration = 0d;
        for (var i = 0; i < tracks; i++)
        {
            if (file.Position + 8 > file.Length || Encoding.ASCII.GetString(reader.ReadBytes(4)) != "MTrk") throw new InvalidDataException("MIDI 音轨无效。");
            var length = BinaryPrimitives.ReadUInt32BigEndian(reader.ReadBytes(4));
            if (length < 4 || file.Position + length > file.Length) throw new InvalidDataException("MIDI 音轨数据不完整。");
            var end = file.Position + length;
            byte runningStatus = 0;
            var ended = false; long tick = 0;
            var active = new int[16 * 128];
            var trackTempos = new List<(long Tick, int Tempo)>();
            while (file.Position < end)
            {
                tick += ReadVariableLength(reader, end);
                RequireBytes(reader, end, 1);
                var status = reader.ReadByte();
                if (status < 0x80) { file.Position--; status = runningStatus; }
                if (status == 0xff)
                {
                    RequireBytes(reader, end, 1);
                    var type = reader.ReadByte(); var size = ReadVariableLength(reader, end);
                    RequireBytes(reader, end, size);
                    if (type == 0x2f)
                    {
                        if (size != 0 || file.Position != end) throw new InvalidDataException("MIDI 结束事件无效。");
                        ended = true;
                    }
                    if (type == 0x51)
                    {
                        if (size != 3) throw new InvalidDataException("MIDI 速度事件无效。");
                        var tempo = (reader.ReadByte() << 16) | (reader.ReadByte() << 8) | reader.ReadByte();
                        if (tempo == 0) throw new InvalidDataException("MIDI 速度不能为零。");
                        trackTempos.Add((tick, tempo));
                    }
                    else file.Position += size;
                }
                else if (status is 0xf0 or 0xf7)
                {
                    var size = ReadVariableLength(reader, end); RequireBytes(reader, end, size);
                    file.Position += size; runningStatus = 0;
                }
                else if (status is >= 0x80 and <= 0xef)
                {
                    runningStatus = status;
                    RequireBytes(reader, end, (status & 0xf0) is 0xc0 or 0xd0 ? 1 : 2);
                    var first = reader.ReadByte();
                    var second = (status & 0xf0) is 0xc0 or 0xd0 ? 0 : reader.ReadByte();
                    if (first > 127 || second > 127) throw new InvalidDataException("MIDI 事件数据无效。");
                    var key = (status & 15) * 128 + first;
                    if ((status & 0xf0) == 0x90 && second > 0) { notes++; active[key]++; }
                    else if ((status & 0xf0) == 0x80 || (status & 0xf0) == 0x90 && second == 0)
                        active[key] = Math.Max(0, active[key] - 1);
                }
                else throw new InvalidDataException("MIDI 事件状态无效。");
                if (file.Position > end) throw new InvalidDataException("MIDI 事件越过音轨边界。");
            }
            if (!ended) throw new InvalidDataException("MIDI 音轨缺少结束事件。");
            unclosed += active.Sum(); lastTick = Math.Max(lastTick, tick);
            tempos.AddRange(trackTempos);
            independentDuration = Math.Max(independentDuration, MidiSeconds(tick, division, trackTempos));
        }
        return new("MIDI", DurationSeconds: format == 2 ? independentDuration : MidiSeconds(lastTick, division, tempos), Tracks: tracks, Notes: notes,
            Warnings: unclosed > 0 ? ["MIDI 存在未关闭的音符，请在音乐软件中检查延音与音符时长。"] : []);
    }

    private static double MidiSeconds(long tick, ushort division, List<(long Tick, int Tempo)> tempos)
    {
        if ((division & 0x8000) != 0)
        {
            var fps = -(sbyte)(division >> 8);
            return tick / ((fps == 29 ? 30000d / 1001 : fps) * (division & 255));
        }
        long previous = 0; var tempo = 500000; var seconds = 0d;
        foreach (var change in tempos.OrderBy(x => x.Tick))
        {
            seconds += (change.Tick - previous) * (double)tempo / division / 1000000;
            previous = change.Tick; tempo = change.Tempo;
        }
        return seconds + (tick - previous) * (double)tempo / division / 1000000;
    }

    private static void RequireBytes(BinaryReader reader, long end, long count)
    {
        if (count < 0 || reader.BaseStream.Position + count > end) throw new InvalidDataException("MIDI 事件越过音轨边界。");
    }

    private static int ReadVariableLength(BinaryReader reader, long end)
    {
        var value = 0;
        for (var i = 0; i < 4; i++) { RequireBytes(reader, end, 1); var next = reader.ReadByte(); value = (value << 7) | (next & 127); if ((next & 128) == 0) return value; }
        throw new InvalidDataException("MIDI 事件长度无效。");
    }

    private static ArtifactInfo ReadSubtitles(string path)
    {
        var text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text))
        {
            var json = Path.ChangeExtension(path, ".json");
            if (!File.Exists(json)) throw new InvalidDataException("空字幕缺少对应的静音识别记录。");
            using var document = JsonDocument.Parse(File.ReadAllText(json));
            if (!document.RootElement.TryGetProperty("segments", out var segments) || segments.ValueKind != JsonValueKind.Array || segments.GetArrayLength() != 0)
                throw new InvalidDataException("空字幕缺少对应的静音识别记录。");
            return new("SRT", Subtitles: 0, Warnings: ["未检测到语音，已保存空字幕和识别记录。"]);
        }
        return ReadSubtitleText(text);
    }

    public static void ValidateSubtitleText(string text) => ReadSubtitleText(text);

    private static ArtifactInfo ReadSubtitleText(string text)
    {
        var blocks = SubtitleBlockSplitRegex().Split(text.TrimStart('\uFEFF').Trim().Replace("\r\n", "\n"));
        var ids = new HashSet<int>(); var previousStart = -1d; var duration = 0d;
        foreach (var block in blocks)
        {
            var lines = block.Split('\n');
            if (lines.Length < 3 || !int.TryParse(lines[0].Trim(), out var id) || id <= 0 || !ids.Add(id)
                || string.IsNullOrWhiteSpace(string.Join("\n", lines.Skip(2)))) throw new InvalidDataException("SRT 字幕块缺少有效编号、时间轴或正文。");
            var times = lines[1].Split("-->", StringSplitOptions.TrimEntries);
            if (times.Length != 2 || !TrySubtitleTime(times[0], out var start) || !TrySubtitleTime(times[1], out var end)
                || end <= start || start < previousStart) throw new InvalidDataException("SRT 时间范围或片段顺序无效。");
            previousStart = start; duration = Math.Max(duration, end);
        }
        return new("SRT", DurationSeconds: duration, Subtitles: ids.Count);
    }

    private static bool TrySubtitleTime(string text, out double seconds)
    {
        seconds = 0;
        var match = SubtitleTimeRegex().Match(text);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var hours)) return false;
        seconds = hours * 3600d + int.Parse(match.Groups[2].Value) * 60 + int.Parse(match.Groups[3].Value) + int.Parse(match.Groups[4].Value) / 1000d;
        return true;
    }
}
