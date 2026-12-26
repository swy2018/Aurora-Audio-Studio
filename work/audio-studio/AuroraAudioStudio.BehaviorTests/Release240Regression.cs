using System.Buffers.Binary;
using System.Text;
using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;

internal static class Release240Regression
{
    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "Aurora-Release240-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var passed = 0;

        void Check(bool value, string name)
        {
            if (!value) throw new Exception("Release240 FAIL: " + name);
            passed++;
            Console.WriteLine("PASS [2.4.0] " + name);
        }

        void Reject(Action action, string name)
        {
            var threw = false;
            try { action(); }
            catch (InvalidDataException) { threw = true; }
            Check(threw, name);
        }

        void Fixture(string path, string content = "fixture")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        // 1. Multi-format audio validation (FLAC / MP3 / M4A / OGG) + adversarial corrupted files.
        var flac = WriteMinimalFlac(Path.Combine(root, "sample.flac"), 48000, 2, 16, 192, includeFrame: true);
        var flacInfo = ArtifactValidator.Inspect(flac);
        Check(flacInfo.Format == "FLAC" && flacInfo.SampleRate == 48000 && flacInfo.Channels == 2 && Math.Abs((flacInfo.DurationSeconds ?? 0) - (192.0 / 48000.0)) < 0.001,
            "FLAC STREAMINFO + RFC CRC-8/CRC-16 audio frame parses sample rate, channels, and duration");
        var flac32 = WriteMinimalFlac(Path.Combine(root, "sample32.flac"), 48000, 2, 32, 192, includeFrame: true);
        var flac32Info = ArtifactValidator.Inspect(flac32);
        Check(flac32Info.Format == "FLAC" && flac32Info.SampleRate == 48000 && flac32Info.Channels == 2,
            "32-bit FLAC (sample-size code 7) is accepted");
        var streamFlac = WriteMinimalFlac(Path.Combine(root, "stream.flac"), 44100, 2, 16, 0, includeFrame: true);
        var streamFlacInfo = ArtifactValidator.Inspect(streamFlac);
        Check(streamFlacInfo.Format == "FLAC" && streamFlacInfo.SampleRate == 44100 && streamFlacInfo.DurationSeconds is null,
            "FLAC with totalSamples=0 (streaming) is accepted with unknown duration");
        var headerOnlyFlac = WriteMinimalFlac(Path.Combine(root, "header-only.flac"), 48000, 2, 16, 192, includeFrame: false);
        Reject(() => ArtifactValidator.Validate(headerOnlyFlac), "header-only 42B FLAC without audio frames is rejected");
        var badCrcFlac = Path.Combine(root, "bad-crc.flac");
        var flacCorruptBytes = File.ReadAllBytes(flac);
        flacCorruptBytes[^1] ^= 0xFF;
        File.WriteAllBytes(badCrcFlac, flacCorruptBytes);
        Reject(() => ArtifactValidator.Validate(badCrcFlac), "FLAC with corrupted frame CRC-16 is rejected");
        var badFlac = Path.Combine(root, "bad.flac");
        File.WriteAllBytes(badFlac, Encoding.ASCII.GetBytes("NOTF" + new string('\0', 40)));
        Reject(() => ArtifactValidator.Validate(badFlac), "corrupted FLAC header is rejected");

        var mp3 = WriteMinimalMp3(Path.Combine(root, "sample.mp3"));
        var mp3Info = ArtifactValidator.Inspect(mp3);
        Check(mp3Info.Format == "MP3" && mp3Info.SampleRate == 44100 && mp3Info.Channels == 2 && (mp3Info.DurationSeconds ?? 0) > 0,
            "MP3 ID3v2 + multi-frame MPEG-1 Layer III parses sample rate, channels, and duration");
        var crcXingMp3 = WriteCrcVbrXingMp3(Path.Combine(root, "crc-xing.mp3"), vbrDataFrames: 9, claimedVbrFrames: 10);
        var xingInfo = ArtifactValidator.Inspect(crcXingMp3);
        var expectedXingSec = 10 * 1152.0 / 44100.0; // ~0.261s; CBR from frame0 128kbps on 2289B would be ~0.143s!
        Check(xingInfo.Format == "MP3" && Math.Abs((xingInfo.DurationSeconds ?? 0) - expectedXingSec) < 0.01,
            "CRC-protected VBR MP3 Xing header accounts for 2-byte CRC and differs significantly from CBR fallback");
        var forgedXingMp3 = WriteCrcVbrXingMp3(Path.Combine(root, "forged-xing.mp3"), vbrDataFrames: 1, claimedVbrFrames: 10);
        var forgedInfo = ArtifactValidator.Inspect(forgedXingMp3);
        Check((forgedInfo.DurationSeconds ?? 99) < 0.1, "Forged Xing claiming 10 frames in 2-frame file fails MPEG min-frame-size guard");
        var xingOnlyMp3 = WriteCrcVbrXingMp3(Path.Combine(root, "xing-only.mp3"), vbrDataFrames: 0, claimedVbrFrames: 10);
        Reject(() => ArtifactValidator.Validate(xingOnlyMp3), "MP3 truncated to only Xing metadata frame (no audio frames) is rejected");
        var truncatedSecondMp3 = Path.Combine(root, "trunc2.mp3");
        File.WriteAllBytes(truncatedSecondMp3, File.ReadAllBytes(mp3)[..(10 + 417 + 4)]);
        Reject(() => ArtifactValidator.Validate(truncatedSecondMp3), "MP3 with truncated second frame (header only) is rejected");
        var trailing2ByteMp3 = Path.Combine(root, "trail2.mp3");
        File.WriteAllBytes(trailing2ByteMp3, File.ReadAllBytes(mp3)[..(10 + 417 + 2)]);
        Reject(() => ArtifactValidator.Validate(trailing2ByteMp3), "MP3 with 2 trailing truncated bytes after frame 1 is rejected");
        var badLayer2Mp3 = WriteLayer2Mp3(Path.Combine(root, "layer2.mp3"));
        Reject(() => ArtifactValidator.Validate(badLayer2Mp3), "MPEG Layer II masquerading as .mp3 is rejected");
        var randomGarbageMp3 = Path.Combine(root, "random64k.mp3");
        var rng = new Random(20261227);
        var noise = new byte[65536];
        rng.NextBytes(noise);
        File.WriteAllBytes(randomGarbageMp3, noise);
        Reject(() => ArtifactValidator.Validate(randomGarbageMp3), "64 KB random binary data is rejected by second-frame MP3 check");
        var badMp3 = Path.Combine(root, "bad.mp3");
        File.WriteAllBytes(badMp3, new byte[64]);
        Reject(() => ArtifactValidator.Validate(badMp3), "zeroed MP3 without sync frame is rejected");

        var m4a = WriteMinimalM4a(Path.Combine(root, "sample.m4a"), handler: "soun");
        var m4aInfo = ArtifactValidator.Inspect(m4a);
        Check(m4aInfo.Format == "M4A" && m4aInfo.SampleRate == 44100 && m4aInfo.Channels == 2,
            "M4A container with ftyp+soun trak+stsd+stsz+stco+mdat validates sample rate and channels");
        var truncatedStszM4a = WriteMinimalM4a(Path.Combine(root, "trunc-stsz.m4a"), handler: "soun", omitStszEntries: true);
        Reject(() => ArtifactValidator.Validate(truncatedStszM4a), "M4A with variable stsz claiming samples without entry table is rejected");
        var missingStcoM4a = WriteMinimalM4a(Path.Combine(root, "no-stco.m4a"), handler: "soun", omitStco: true);
        Reject(() => ArtifactValidator.Validate(missingStcoM4a), "M4A missing stco/co64 chunk offsets is rejected");
        var outOfRangeStcoM4a = WriteMinimalM4a(Path.Combine(root, "oob-stco.m4a"), handler: "soun", stcoByteBias: 31);
        Reject(() => ArtifactValidator.Validate(outOfRangeStcoM4a), "M4A with single-chunk stco pointing to last byte of mdat (sample bytes overflow) is rejected");
        var multiChunkOobM4a = WriteMinimalM4a(Path.Combine(root, "multi-chunk-oob.m4a"), handler: "soun", twoChunksOverflow: true);
        Reject(() => ArtifactValidator.Validate(multiChunkOobM4a), "Multi-chunk M4A where stsc+stco chunk spans overflow mdat end is rejected");
        var videoOnlyM4a = WriteMinimalM4a(Path.Combine(root, "video-only.m4a"), handler: "vide");
        Reject(() => ArtifactValidator.Validate(videoOnlyM4a), "video-only MP4 renamed to .m4a is rejected");
        var emptyBoxM4a = WriteEmptyBoxM4a(Path.Combine(root, "empty-box.m4a"));
        Reject(() => ArtifactValidator.Validate(emptyBoxM4a), "M4A with empty ftyp/moov/mdat boxes is rejected");

        var oggVorbis = WriteMinimalOggVorbis(Path.Combine(root, "sample-vorbis.ogg"), 44100, 2);
        var vorbisInfo = ArtifactValidator.Inspect(oggVorbis);
        Check(vorbisInfo.Format == "OGG" && vorbisInfo.SampleRate == 44100 && vorbisInfo.Channels == 2,
            "OGG Vorbis 3-header sequence + audio packet parses sample rate and channels");
        var vorbisMissingSetup = WriteOggPages(Path.Combine(root, "vorbis-no-setup.ogg"),
            [(0x02, 1u, 0L, BuildVorbisIdPayload(44100, 2)), (0x00, 1u, 960L, [0x00, 2, 3, 4])]);
        Reject(() => ArtifactValidator.Validate(vorbisMissingSetup), "OGG Vorbis missing comment/setup headers is rejected");
        var oggOpus = WriteMinimalOggOpus(Path.Combine(root, "sample-opus.ogg"), 2);
        var opusInfo = ArtifactValidator.Inspect(oggOpus);
        Check(opusInfo.Format == "OGG" && opusInfo.SampleRate == 48000 && opusInfo.Channels == 2,
            "OGG OpusHead + OpusTags + audio packet parses 48 kHz and channel count");
        var opusNoTags = WriteOggPages(Path.Combine(root, "opus-no-tags.ogg"),
            [(0x02, 1u, 0L, BuildOpusHeadPayload(2)), (0x00, 1u, 960L, [0xFC, 0xFF, 0xFE, 0x01])]);
        Reject(() => ArtifactValidator.Validate(opusNoTags), "OGG Opus skipping required OpusTags header is rejected");
        var opusTagsOnlyOgg = WriteOggPages(Path.Combine(root, "opus-tags-only.ogg"),
            [(0x02, 1u, 0L, BuildOpusHeadPayload(2)), (0x00, 1u, 0L, Encoding.ASCII.GetBytes("OpusTags\x04\0\0\0test"))]);
        Reject(() => ArtifactValidator.Validate(opusTagsOnlyOgg), "OGG with only OpusHead + OpusTags (no audio packet) is rejected");
        var bosOnlyOgg = WriteOggPage(Path.Combine(root, "bos-only.ogg"), BuildOpusHeadPayload(2), includeSecondPage: false);
        Reject(() => ArtifactValidator.Validate(bosOnlyOgg), "BOS-only OGG without subsequent audio page is rejected");
        var unknownCodecOgg = WriteOggPage(Path.Combine(root, "unknown-codec.ogg"), Encoding.ASCII.GetBytes("UNKNOWN_CODEC_HEADER_0123456789"), includeSecondPage: true);
        Reject(() => ArtifactValidator.Validate(unknownCodecOgg), "OGG with unsupported codec header is rejected");
        var badOgg = Path.Combine(root, "bad.ogg");
        File.WriteAllBytes(badOgg, new byte[40]);
        Reject(() => ArtifactValidator.Validate(badOgg), "invalid OGG capture pattern is rejected");

        var multiDir = Path.Combine(root, "multi-audio");
        Directory.CreateDirectory(multiDir);
        File.Copy(flac, Path.Combine(multiDir, "vocals.flac"));
        File.Copy(mp3, Path.Combine(multiDir, "instrumental.mp3"));
        var collected = ArtifactValidator.Collect("separation", multiDir);
        Check(collected.Count == 2 && collected.Any(p => p.EndsWith(".flac")) && collected.Any(p => p.EndsWith(".mp3")),
            "ArtifactValidator.Collect accepts FLAC and MP3 stems");

        // 2. NativeWorkbenchOutputWatcher accepts non-WAV multi-format outputs (FLAC/MP3).
        var watchOut = Path.Combine(root, "watch-out");
        var watchReceipts = Path.Combine(root, "watch-receipts");
        Directory.CreateDirectory(watchOut);
        using (var watcher = new NativeWorkbenchOutputWatcher(watchOut, watchReceipts, "music", "ace-music-flash", "cuda", "2026.12.27"))
        {
            File.Copy(flac, Path.Combine(watchOut, "song.flac"));
            File.Copy(mp3, Path.Combine(watchOut, "song.mp3"));
            watcher.ScanOnce(requireStability: false);
            var receipts = Directory.GetFiles(watchReceipts, "*.json");
            Check(receipts.Length == 2, "NativeWorkbenchOutputWatcher emits receipts for generated FLAC and MP3 audio");
        }

        // 3. 2.4.0 native model catalog, offline auxiliary health checks, install planner, rollback, and handoff flags.
        var settings = new SettingsService(Path.Combine(root, "state"));
        settings.Current.LocalAiRoot = Path.Combine(root, "localai");
        settings.Current.Language = "en-US";
        var catalog = new ModelCatalogService(settings);
        var updater = new ModelUpdateService(catalog, settings);

        var qwen06 = catalog.Find("qwen3-asr-06b")!;
        var qwen17 = catalog.Find("qwen3-asr-17b")!;
        var aligner = catalog.Find("qwen3-forced-aligner")!;
        var indexTts = catalog.Find("indextts-2-5")!;
        Check(qwen06.IsRunnable && qwen17.IsRunnable && indexTts.IsRunnable && !aligner.IsRunnable,
            "Qwen3-ASR 0.6B/1.7B and IndexTTS-2.5 are runnable while ForcedAligner is a shared companion component");

        var qwen06Root = Path.Combine(settings.Current.LocalAiRoot, qwen06.RelativeRoot);
        Fixture(Path.Combine(qwen06Root, qwen06.Marker), "weights");
        var asrEnvLogical = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "qwen3-asr-env");
        var asrEnvV1 = RuntimeEnvironment.CreateCandidate(settings.Current.LocalAiRoot);
        var asrEnvV2 = RuntimeEnvironment.CreateCandidate(settings.Current.LocalAiRoot);
        Fixture(Path.Combine(asrEnvV1, "Scripts", "python.exe"), "py1");
        Fixture(Path.Combine(asrEnvV2, "Scripts", "python.exe"), "py2");
        Check(!catalog.IsInstalled(qwen06), "Qwen3-ASR weights without processor/config files and Python are not ready");
        RuntimeEnvironment.Activate(asrEnvLogical, asrEnvV1);
        Check(!catalog.IsInstalled(qwen06), "Qwen3-ASR weights+Python without config.json/processor_config.json/tokenizer files are not ready");
        foreach (var cfg in new[] { "config.json", "processor_config.json", "tokenizer.json", "tokenizer_config.json" })
            Fixture(Path.Combine(qwen06Root, cfg), "{}");
        Check(catalog.IsInstalled(qwen06), "Qwen3-ASR becomes ready once weights, processor/tokenizer configs, and qwen3-asr-env Python exist");
        // Verify joint Qwen3-ASR weights + paired runtime rollback.
        Fixture(Path.Combine(qwen06Root, ".aurora-revision"), "asr-rev-1");
        Fixture(Path.Combine(qwen06Root, ".aurora-paired-runtime"), Path.GetFullPath(asrEnvV1));
        ModelInstallTransaction.Prepare(qwen06Root, "asr-rev-2");
        Fixture(Path.Combine(ModelInstallTransaction.StagingPath(qwen06Root), qwen06.Marker), "weights-v2");
        Fixture(Path.Combine(ModelInstallTransaction.StagingPath(qwen06Root), ".aurora-revision"), "asr-rev-2");
        Fixture(Path.Combine(ModelInstallTransaction.StagingPath(qwen06Root), ".aurora-paired-runtime"), Path.GetFullPath(asrEnvV2));
        ModelInstallTransaction.Commit(qwen06Root);
        RuntimeEnvironment.Activate(asrEnvLogical, asrEnvV2);
        Check(catalog.GetState(qwen06).CanRollback, "Qwen3-ASR exposes CanRollback when weights and paired runtime have previous snapshots");
        var asrRb = await updater.RollbackAsync(qwen06);
        Check(asrRb.Success && File.ReadAllText(Path.Combine(qwen06Root, ".aurora-revision")) == "asr-rev-1" && RuntimeEnvironment.Resolve(asrEnvLogical) == asrEnvV1,
            "Qwen3-ASR RollbackAsync jointly restores previous weights and paired qwen3-asr-env");

        var indexRoot = Path.Combine(settings.Current.LocalAiRoot, indexTts.RelativeRoot);
        Fixture(Path.Combine(indexRoot, "config.yaml"), "cfg");
        Check(!catalog.IsInstalled(indexTts), "IndexTTS-2.5 config.yaml alone is not reported ready");
        foreach (var f in new[]
        {
            "gpt.pth", "s2mel.pth", "codec.pth", "multilingual_zh_ja_yue_char_del.tiktoken", "wav2vec2bert_stats.pt",
            "feat1.pt", "feat2.pt", Path.Combine("qwen0.6bemo4-merge", "model.safetensors"),
            Path.Combine("hf_cache", "w2v-bert-2.0", "config.json"),
            Path.Combine("hf_cache", "w2v-bert-2.0", "model.safetensors"),
            Path.Combine("hf_cache", "campplus_cn_common.bin"),
            Path.Combine("hf_cache", "bigvgan", "config.json"),
            Path.Combine("hf_cache", "bigvgan", "bigvgan_generator.pt")
        }) Fixture(Path.Combine(indexRoot, f), "weights");
        var indexApp = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "indextts-app");
        var indexEnvLogical = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "indextts-env");
        var indexEnvV1 = RuntimeEnvironment.CreateCandidate(settings.Current.LocalAiRoot);
        var indexEnvV2 = RuntimeEnvironment.CreateCandidate(settings.Current.LocalAiRoot);
        Fixture(Path.Combine(indexApp, "webui.py"), "v1");
        Fixture(Path.Combine(indexEnvV1, "Scripts", "python.exe"), "py1");
        Fixture(Path.Combine(indexEnvV2, "Scripts", "python.exe"), "py2");
        RuntimeEnvironment.Activate(indexEnvLogical, indexEnvV1);
        Check(!catalog.IsInstalled(indexTts), "IndexTTS-2.5 missing MaskGCT hf_cache/semantic_codec_model.safetensors is not ready");
        Fixture(Path.Combine(indexRoot, "hf_cache", "semantic_codec_model.safetensors"), "maskgct");
        Check(catalog.IsInstalled(indexTts), "IndexTTS-2.5 becomes ready only when all v2.5 weights, 4 hf_cache auxiliary models, webui.py, and indextts-env Python exist");

        // Verify joint IndexTTS-2.5 rollback restores weights, indextts-app, and indextts-env together.
        Fixture(Path.Combine(indexRoot, ".aurora-paired-runtime"), Path.GetFullPath(indexEnvV1));
        Fixture(Path.Combine(indexRoot, ".aurora-revision"), "rev-v1");
        ModelInstallTransaction.Prepare(indexApp, "app-v2");
        Fixture(Path.Combine(ModelInstallTransaction.StagingPath(indexApp), "webui.py"), "v2");
        ModelInstallTransaction.Commit(indexApp);
        ModelInstallTransaction.Prepare(indexRoot, "weights-v2");
        Fixture(Path.Combine(ModelInstallTransaction.StagingPath(indexRoot), "config.yaml"), "cfg-v2");
        Fixture(Path.Combine(ModelInstallTransaction.StagingPath(indexRoot), ".aurora-paired-runtime"), Path.GetFullPath(indexEnvV2));
        Fixture(Path.Combine(ModelInstallTransaction.StagingPath(indexRoot), ".aurora-revision"), "rev-v2");
        ModelInstallTransaction.Commit(indexRoot);
        RuntimeEnvironment.Activate(indexEnvLogical, indexEnvV2);
        // Verify missing indextts-app previous aborts rollback cleanly without mutating weights or env.
        var savedPrevApp = ModelInstallTransaction.PreviousPath(indexApp);
        var parkedPrevApp = savedPrevApp + ".parked";
        Directory.Move(savedPrevApp, parkedPrevApp);
        var blockedRb = await updater.RollbackAsync(indexTts);
        Check(!blockedRb.Success
            && File.ReadAllText(Path.Combine(indexRoot, ".aurora-revision")) == "rev-v2"
            && RuntimeEnvironment.Resolve(indexEnvLogical) == indexEnvV2,
            "IndexTTS-2.5 RollbackAsync aborts cleanly when paired indextts-app snapshot is missing");
        Directory.Move(parkedPrevApp, savedPrevApp);

        var indexRb = await updater.RollbackAsync(indexTts);
        Check(indexRb.Success
            && File.ReadAllText(Path.Combine(indexApp, "webui.py")) == "v1"
            && File.ReadAllText(Path.Combine(indexRoot, ".aurora-revision")) == "rev-v1"
            && RuntimeEnvironment.Resolve(indexEnvLogical) == indexEnvV1,
            "IndexTTS-2.5 RollbackAsync atomically restores weights, indextts-app code, and paired indextts-env");

        var indexPlan = ModelInstallPlanner.Create(indexTts, settings.Current.LocalAiRoot);
        Check(indexPlan.EstimatedDownload == "≈ 9.5 GB" && indexPlan.RecommendedFreeSpace == "≈ 20 GB",
            "IndexTTS-2.5 warm install planner includes checkpoint and offline auxiliary model budgets");

        // Pipeline handoff flags on ArtifactDisplay
        var audioArtifact = new ArtifactDisplay { ProjectName = "Demo", Kind = "music", Path = Path.Combine(root, "sample.flac"), CreatedAt = DateTimeOffset.UtcNow };
        var stemArtifact = new ArtifactDisplay { ProjectName = "Demo", Kind = "separation", Path = Path.Combine(multiDir, "vocals.flac"), CreatedAt = DateTimeOffset.UtcNow };
        var midiArtifact = new ArtifactDisplay { ProjectName = "Demo", Kind = "transcription", Path = Path.Combine(root, "song.mid"), CreatedAt = DateTimeOffset.UtcNow };
        Check(audioArtifact.IsAudioArtifact && audioArtifact.CanSeparate && audioArtifact.CanTranscribe && audioArtifact.CanSubtitle,
            "FLAC audio artifact enables Separation, MIDI, and Subtitle handoffs");
        Check(stemArtifact.IsAudioArtifact && stemArtifact.IsStem && stemArtifact.CanSeparate && stemArtifact.CanTranscribe && stemArtifact.CanSubtitle,
            "Stem artifact enables re-separation, MIDI, All-Stems MIDI, and Subtitle handoffs");
        Check(!midiArtifact.IsAudioArtifact && !midiArtifact.CanSeparate && !midiArtifact.CanTranscribe && !midiArtifact.CanSubtitle,
            "MIDI artifact does not enable audio-input pipeline handoffs");

        // 4. Score Preview 2.0, Stem Mixer 2.0 HTML & Native Chunked WAV Export Bridge.
        var demoArrangement = new ScoreArrangement(
            [new ArrangedPart("Grand <Piano>", MidiScore.Instruments[0], [new ArrangedNote(0, 480, 60, 100, 1), new ArrangedNote(480, 480, 64, 100, 1)], 0, 0)],
            [new ScoreTempo(0, 500000)],
            new ScoreOptions());
        var scoreHtml = ScorePreviewHtml.Render(demoArrangement, new Uri("http://127.0.0.1:9999/tok/review.wav"), false, "en-US");
        Check(scoreHtml.Contains("staticLayer", StringComparison.Ordinal)
            && scoreHtml.Contains("fullRange", StringComparison.Ordinal)
            && scoreHtml.Contains("loopBtn", StringComparison.Ordinal)
            && scoreHtml.Contains("sourceBtn", StringComparison.Ordinal)
            && scoreHtml.Contains("lostpointercapture", StringComparison.Ordinal)
            && scoreHtml.Contains("!draggingLoop", StringComparison.Ordinal)
            && !scoreHtml.Contains("Grand <Piano>", StringComparison.Ordinal),
            "ScorePreviewHtml 2.0 includes offscreen cache, full-range toggle, safe A-B loop drag, review/synth toggle, and HTML escaping");

        var mixerHtml = StemMixerHtml.Render("Session <2.4>", [new StemTrack("vocals", new Uri("http://127.0.0.1:9999/tok/1")), new StemTrack("drums", new Uri("http://127.0.0.1:9999/tok/2"))], false, "zh-CN");
        Check(mixerHtml.Contains("OfflineCtx", StringComparison.Ordinal)
            && mixerHtml.Contains("encodePcm16Wav", StringComparison.Ordinal)
            && mixerHtml.Contains("abBtn", StringComparison.Ordinal)
            && mixerHtml.Contains("exportBtn", StringComparison.Ordinal)
            && mixerHtml.Contains("fmtDb", StringComparison.Ordinal)
            && mixerHtml.Contains("__auroraExportAck", StringComparison.Ordinal)
            && mixerHtml.Contains("__auroraExportResult", StringComparison.Ordinal)
            && mixerHtml.Contains("MUTED_EXPORT_LABEL", StringComparison.Ordinal)
            && mixerHtml.Contains("Session &lt;2.4&gt;", StringComparison.Ordinal),
            "StemMixerHtml 2.0 includes OfflineAudioContext WAV export, host bridge callbacks, muted-export guard, A/B, dB readout, and HTML escaping");

        // Test StemMixExportSession end-to-end chunked WAV transfer + validation + corrupt rejection.
        var wavBytes = BuildMinimalWavBytes();
        var exportDir = Path.Combine(root, "mix-exports");
        var exportDest = Path.Combine(exportDir, "exported-mix.wav");
        using (var session = new StemMixExportSession())
        {
            var chunk0 = Convert.ToBase64String(wavBytes.AsSpan(0, 30));
            var chunk1 = Convert.ToBase64String(wavBytes.AsSpan(30));
            session.Begin("exp-1", exportDest, wavBytes.Length, 2);
            Check(session.WriteChunk("exp-1", 0, chunk0) == 1 && session.WriteChunk("exp-1", 1, chunk1) == 2,
                "StemMixExportSession accepts sequential base64 WAV chunks");
            var saved = session.Commit("exp-1");
            Check(saved == Path.GetFullPath(exportDest) && File.Exists(exportDest) && File.ReadAllBytes(exportDest).SequenceEqual(wavBytes),
                "StemMixExportSession validates and atomically writes exported WAV");

            var badDest = Path.Combine(exportDir, "corrupt-mix.wav");
            var corruptPayload = Encoding.ASCII.GetBytes("NOT_A_VALID_WAV_FILE_PAYLOAD_0123456789_0123456789");
            session.Begin("exp-bad", badDest, corruptPayload.Length, 1);
            session.WriteChunk("exp-bad", 0, Convert.ToBase64String(corruptPayload));
            Reject(() => session.Commit("exp-bad"), "StemMixExportSession rejects invalid WAV payload and leaves destination absent");
            Check(!File.Exists(badDest) && !Directory.EnumerateFiles(exportDir, "*.tmp*").Any(),
                "StemMixExportSession cleans staging temp files after failed validation");
        }

        // Test StemMixerHtml excludes derived mix exports and honors authoritative project stem lists.
        var stemDir = Path.Combine(root, "stems-mix-guard");
        Directory.CreateDirectory(stemDir);
        var sVocals = Path.Combine(stemDir, "song_vocals.wav");
        var sDrums = Path.Combine(stemDir, "song_drums.wav");
        var sExportedMix = Path.Combine(stemDir, "song-stem-mix.wav");
        var sCustomNamedExport = Path.Combine(stemDir, "final_master.wav");
        File.WriteAllBytes(sVocals, wavBytes);
        File.WriteAllBytes(sDrums, wavBytes);
        File.WriteAllBytes(sExportedMix, wavBytes);
        File.WriteAllBytes(sCustomNamedExport, wavBytes);
        var discoveredFallback = StemMixerHtml.DiscoverSiblingStems(sVocals);
        Check(!discoveredFallback.Contains(sExportedMix, StringComparer.OrdinalIgnoreCase),
            "StemMixerHtml fallback discovery excludes derived -stem-mix.wav exports");
        var discoveredAuth = StemMixerHtml.DiscoverSiblingStems(sVocals, [sVocals, sDrums]);
        Check(discoveredAuth.Count == 2
            && discoveredAuth.Contains(sVocals, StringComparer.OrdinalIgnoreCase)
            && discoveredAuth.Contains(sDrums, StringComparer.OrdinalIgnoreCase)
            && !discoveredAuth.Contains(sCustomNamedExport, StringComparer.OrdinalIgnoreCase),
            "StemMixerHtml authoritative stem discovery excludes arbitrary exported mixes placed in the stem folder");

        // 5. ModelInstallTransaction: trusted origin ownership, CommitWithReceipt/RevertCommit, and PruneStaleRetained.
        var txnTarget = Path.Combine(root, "txn", "model");
        Fixture(Path.Combine(txnTarget, "current.txt"), "v1");
        Directory.SetLastWriteTimeUtc(txnTarget, DateTime.UtcNow.AddDays(-30));
        // Pre-existing untrusted .aurora-previous MUST NOT gain a retained marker or be auto-pruned.
        var untrustedPrev = ModelInstallTransaction.PreviousPath(txnTarget);
        Fixture(Path.Combine(untrustedPrev, "manual-user-backup.txt"), "precious");
        ModelInstallTransaction.Prepare(txnTarget, "rev-2");
        Fixture(Path.Combine(ModelInstallTransaction.StagingPath(txnTarget), "current.txt"), "v2");
        ModelInstallTransaction.Commit(txnTarget);
        var untrustedRotated = Directory.GetDirectories(Path.Combine(root, "txn"), "model.aurora-previous.retained-*");
        Check(untrustedRotated.Length == 1 && !File.Exists(Path.Combine(untrustedRotated[0], ".aurora-txn-retained")),
            "Commit never stamps auto-prune marker onto pre-existing untrusted .aurora-previous directory");
        Directory.SetLastWriteTimeUtc(untrustedRotated[0], DateTime.UtcNow.AddDays(-30));
        Check(ModelInstallTransaction.PruneStaleRetained(txnTarget, TimeSpan.FromDays(7)) == 0 && Directory.Exists(untrustedRotated[0]),
            "PruneStaleRetained preserves aged rotated directory that lacked trusted transaction origin");

        // Now .aurora-previous holds transaction-owned v1; committing v3 rotates v1 into a trusted .retained-* backup.
        ModelInstallTransaction.Prepare(txnTarget, "rev-3");
        Fixture(Path.Combine(ModelInstallTransaction.StagingPath(txnTarget), "current.txt"), "v3");
        var v3Receipt = ModelInstallTransaction.CommitWithReceipt(txnTarget);
        var trustedRotated = Directory.GetDirectories(Path.Combine(root, "txn"), "model.aurora-previous.retained-*")
            .Where(d => File.Exists(Path.Combine(d, ".aurora-txn-retained"))).ToArray();
        Check(trustedRotated.Length == 1, "Commit refreshes timestamp of newly rotated trusted .retained-* backup so old installs are not pruned immediately");

        // Verify RevertCommit atomically restores active v2 AND previous v1 (including read-only .git objects in v3!).
        var roV3Git = Path.Combine(txnTarget, ".git", "objects", "cd", "999999");
        Fixture(roV3Git, "ro-obj");
        File.SetAttributes(roV3Git, FileAttributes.ReadOnly);
        ModelInstallTransaction.RevertCommit(v3Receipt);
        Check(File.ReadAllText(Path.Combine(txnTarget, "current.txt")) == "v2"
            && File.ReadAllText(Path.Combine(ModelInstallTransaction.PreviousPath(txnTarget), "current.txt")) == "v1",
            "RevertCommit atomically isolates failed candidate with read-only .git objects and restores both active target and prior previous snapshot");

        // Now age a genuine retained backup (32-hex GUID + marker) containing read-only .git/objects files,
        // and also place an aged non-transaction user folder that MUST NOT be deleted.
        var agedRetained = ModelInstallTransaction.PreviousPath(txnTarget) + ".retained-" + Guid.NewGuid().ToString("N");
        var roGitFile = Path.Combine(agedRetained, ".git", "objects", "ab", "123456");
        Fixture(roGitFile, "pack");
        Fixture(Path.Combine(agedRetained, ".aurora-txn-retained"), "2026-01-01T00:00:00Z");
        File.SetAttributes(roGitFile, FileAttributes.ReadOnly);
        Directory.SetLastWriteTimeUtc(agedRetained, DateTime.UtcNow.AddDays(-10));
        var userFolder = ModelInstallTransaction.PreviousPath(txnTarget) + ".retained-personal";
        Fixture(Path.Combine(userFolder, "notes.txt"), "keep");
        Directory.SetLastWriteTimeUtc(userFolder, DateTime.UtcNow.AddDays(-30));
        var pruned = ModelInstallTransaction.PruneStaleRetained(txnTarget, TimeSpan.FromDays(7));
        Check(pruned == 1 && !Directory.Exists(agedRetained)
            && Directory.Exists(userFolder)
            && Directory.Exists(untrustedRotated[0])
            && Directory.Exists(ModelInstallTransaction.PreviousPath(txnTarget))
            && Directory.Exists(txnTarget),
            "PruneStaleRetained deletes aged transaction backups with read-only .git objects while preserving user folders, untrusted backups, and active previous");

        Console.WriteLine($"Release 2.4.0 regression checks passed: {passed}. Fixtures: {root}");
    }

    private static byte[] BuildMinimalWavBytes()
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        bw.Write("RIFF"u8); bw.Write(36 + 16); bw.Write("WAVEfmt "u8);
        bw.Write(16); bw.Write((short)1); bw.Write((short)1); bw.Write(8000); bw.Write(16000); bw.Write((short)2); bw.Write((short)16);
        bw.Write("data"u8); bw.Write(16); bw.Write(new byte[16]);
        bw.Flush();
        return ms.ToArray();
    }

    private static string WriteMinimalFlac(string path, int sampleRate, int channels, int bitsPerSample, ulong totalSamples, bool includeFrame)
    {
        using var ms = new MemoryStream();
        var header = new byte[42];
        header[0] = (byte)'f'; header[1] = (byte)'L'; header[2] = (byte)'a'; header[3] = (byte)'C';
        header[4] = 0x80; // last metadata block + type 0 (STREAMINFO)
        header[5] = 0; header[6] = 0; header[7] = 34; // length 34
        // min/max blocksize = 192
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8, 2), 192);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(10, 2), 192);
        var packed = ((ulong)sampleRate << 44)
            | ((ulong)(channels - 1) << 41)
            | ((ulong)(bitsPerSample - 1) << 36)
            | (totalSamples & 0xFFFFFFFFFUL);
        BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(18, 8), packed);
        ms.Write(header);
        if (includeFrame)
        {
            // Real RFC 9639 single FLAC frame: fixed blocksize 192, rate from STREAMINFO, CONSTANT subframes, valid CRC-8 + CRC-16.
            var sizeCode = bitsPerSample switch { 8 => 1, 12 => 2, 16 => 4, 20 => 5, 24 => 6, 32 => 7, _ => 0 };
            var frame = new List<byte>
            {
                0xFF, 0xF8,
                0x10, // blockCode=1 (192 samples), rateCode=0 (from STREAMINFO)
                (byte)(((channels - 1) << 4) | (sizeCode << 1)),
                0x00 // frame number 0
            };
            byte crc8 = 0;
            foreach (var b in frame)
            {
                crc8 ^= b;
                for (var bit = 0; bit < 8; bit++) crc8 = (crc8 & 0x80) != 0 ? (byte)((crc8 << 1) ^ 0x07) : (byte)(crc8 << 1);
            }
            frame.Add(crc8);
            var bytesPerSample = bitsPerSample / 8;
            for (var ch = 0; ch < channels; ch++)
            {
                frame.Add(0x00); // CONSTANT subframe header (zero pad=0, type=0, wasted=0)
                for (var b = 0; b < bytesPerSample; b++) frame.Add(0x00);
            }
            ushort crc16 = 0;
            foreach (var b in frame)
            {
                crc16 ^= (ushort)(b << 8);
                for (var bit = 0; bit < 8; bit++) crc16 = (crc16 & 0x8000) != 0 ? (ushort)((crc16 << 1) ^ 0x8005) : (ushort)(crc16 << 1);
            }
            frame.Add((byte)(crc16 >> 8));
            frame.Add((byte)(crc16 & 0xFF));
            ms.Write(frame.ToArray());
        }
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    private static string WriteMinimalMp3(string path)
    {
        // ID3v2 header (10 bytes, size 0) + 2 consecutive MPEG-1 Layer III 128 kbps 44.1 kHz stereo frames (417 bytes each).
        var frameLen = 417;
        var buf = new byte[10 + frameLen * 2];
        buf[0] = (byte)'I'; buf[1] = (byte)'D'; buf[2] = (byte)'3'; buf[3] = 3; buf[4] = 0;
        for (var f = 0; f < 2; f++)
        {
            var off = 10 + f * frameLen;
            buf[off] = 0xFF;
            buf[off + 1] = 0xFB; // MPEG1 (11), Layer III (01), no CRC (1)
            buf[off + 2] = 0x90; // 128 kbps (1001), 44100 Hz (00), no padding (0)
            buf[off + 3] = 0x00; // Stereo (00)
        }
        File.WriteAllBytes(path, buf);
        return path;
    }

    private static string WriteCrcVbrXingMp3(string path, int vbrDataFrames, uint claimedVbrFrames)
    {
        // Frame 0: 128 kbps (417 B) with CRC + Xing header; following frames: 64 kbps (208 B) MPEG-1 Layer III.
        // Because frame 0 is 128 kbps while data frames are 64 kbps, CBR fallback gives ~0.143s vs Xing ~0.261s.
        const int frame0Len = 417;
        const int dataFrameLen = 208;
        var buf = new byte[frame0Len + vbrDataFrames * dataFrameLen];
        buf[0] = 0xFF;
        buf[1] = 0xFA; // MPEG1 (11), Layer III (01), WITH CRC (0)
        buf[2] = 0x90; // 128 kbps, 44100 Hz
        buf[3] = 0x00; // Stereo (sideInfo = 32B)
        var xing = 4 + 2 + 32;
        Encoding.ASCII.GetBytes("Xing", buf.AsSpan(xing, 4));
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(xing + 4, 4), 1); // frames flag
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(xing + 8, 4), claimedVbrFrames);
        for (var f = 0; f < vbrDataFrames; f++)
        {
            var off = frame0Len + f * dataFrameLen;
            buf[off] = 0xFF;
            buf[off + 1] = 0xFB; // MPEG1, Layer III, no CRC
            buf[off + 2] = 0x50; // 64 kbps (0101), 44100 Hz (00)
            buf[off + 3] = 0x00; // Stereo
        }
        File.WriteAllBytes(path, buf);
        return path;
    }

    private static string WriteLayer2Mp3(string path)
    {
        var frameLen = 417;
        var buf = new byte[frameLen * 2];
        for (var f = 0; f < 2; f++)
        {
            var off = f * frameLen;
            buf[off] = 0xFF;
            buf[off + 1] = 0xFD; // MPEG1 (11), Layer II (10), no CRC (1)
            buf[off + 2] = 0x90;
            buf[off + 3] = 0x00;
        }
        File.WriteAllBytes(path, buf);
        return path;
    }

    private static byte[] MakeBox(string fourCc, byte[] payload)
    {
        var res = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(res.AsSpan(0, 4), (uint)res.Length);
        Encoding.ASCII.GetBytes(fourCc, res.AsSpan(4, 4));
        Buffer.BlockCopy(payload, 0, res, 8, payload.Length);
        return res;
    }

    private static string WriteMinimalM4a(string path, string handler, bool omitStszEntries = false, bool omitStco = false, uint stcoByteBias = 0, bool twoChunksOverflow = false)
    {
        var hdlrPayload = new byte[24];
        Encoding.ASCII.GetBytes(handler, hdlrPayload.AsSpan(8, 4));
        // Valid stsd with 1 mp4a AudioSampleEntry (36B: channels=2, sampleSize=16, sampleRate=44100.0).
        var entry = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(entry.AsSpan(0, 4), 36);
        Encoding.ASCII.GetBytes("mp4a", entry.AsSpan(4, 4));
        BinaryPrimitives.WriteUInt16BigEndian(entry.AsSpan(14, 2), 1); // data_reference_index
        BinaryPrimitives.WriteUInt16BigEndian(entry.AsSpan(24, 2), 2); // channelcount
        BinaryPrimitives.WriteUInt16BigEndian(entry.AsSpan(26, 2), 16); // samplesize
        BinaryPrimitives.WriteUInt32BigEndian(entry.AsSpan(32, 4), 44100u << 16); // samplerate 16.16
        var stsdPayload = new byte[8 + entry.Length];
        BinaryPrimitives.WriteUInt32BigEndian(stsdPayload.AsSpan(4, 4), 1);
        Buffer.BlockCopy(entry, 0, stsdPayload, 8, entry.Length);

        var stszPayload = new byte[omitStszEntries ? 12 : 12 + 4 * 4];
        BinaryPrimitives.WriteUInt32BigEndian(stszPayload.AsSpan(8, 4), 4); // 4 variable-size samples
        if (!omitStszEntries)
        {
            for (var i = 0; i < 4; i++) BinaryPrimitives.WriteUInt32BigEndian(stszPayload.AsSpan(12 + i * 4, 4), 8);
        }
        var stscPayload = new byte[8 + 12];
        BinaryPrimitives.WriteUInt32BigEndian(stscPayload.AsSpan(4, 4), 1); // 1 stsc entry
        BinaryPrimitives.WriteUInt32BigEndian(stscPayload.AsSpan(8, 4), 1); // first_chunk = 1
        BinaryPrimitives.WriteUInt32BigEndian(stscPayload.AsSpan(12, 4), twoChunksOverflow ? 2u : 4u); // samples_per_chunk
        BinaryPrimitives.WriteUInt32BigEndian(stscPayload.AsSpan(16, 4), 1); // sample_desc_index = 1

        var ftyp = MakeBox("ftyp", Encoding.ASCII.GetBytes("M4A \0\0\0\0M4A isom"));
        var stsdBox = MakeBox("stsd", stsdPayload);
        var stszBox = MakeBox("stsz", stszPayload);
        var stscBox = MakeBox("stsc", stscPayload);

        byte[] BuildMoov(uint mdatPayloadOffset)
        {
            using var stblMs = new MemoryStream();
            stblMs.Write(stsdBox);
            stblMs.Write(stszBox);
            stblMs.Write(stscBox);
            if (!omitStco)
            {
                if (twoChunksOverflow)
                {
                    var stcoPayload = new byte[8 + 8];
                    BinaryPrimitives.WriteUInt32BigEndian(stcoPayload.AsSpan(4, 4), 2);
                    BinaryPrimitives.WriteUInt32BigEndian(stcoPayload.AsSpan(8, 4), mdatPayloadOffset + 24);
                    BinaryPrimitives.WriteUInt32BigEndian(stcoPayload.AsSpan(12, 4), mdatPayloadOffset + 24);
                    stblMs.Write(MakeBox("stco", stcoPayload));
                }
                else
                {
                    var stcoPayload = new byte[12];
                    BinaryPrimitives.WriteUInt32BigEndian(stcoPayload.AsSpan(4, 4), 1);
                    BinaryPrimitives.WriteUInt32BigEndian(stcoPayload.AsSpan(8, 4), mdatPayloadOffset + stcoByteBias);
                    stblMs.Write(MakeBox("stco", stcoPayload));
                }
            }
            var stbl = MakeBox("stbl", stblMs.ToArray());
            var minf = MakeBox("minf", stbl);
            var hdlr = MakeBox("hdlr", hdlrPayload);
            var mdiaPayload = new byte[hdlr.Length + minf.Length];
            Buffer.BlockCopy(hdlr, 0, mdiaPayload, 0, hdlr.Length);
            Buffer.BlockCopy(minf, 0, mdiaPayload, hdlr.Length, minf.Length);
            return MakeBox("moov", MakeBox("trak", MakeBox("mdia", mdiaPayload)));
        }

        var probeMoov = BuildMoov(0);
        var mdatPayloadPos = (uint)(ftyp.Length + probeMoov.Length + 8);
        var moov = BuildMoov(mdatPayloadPos);
        var mdat = MakeBox("mdat", new byte[32]);
        using var ms = new MemoryStream();
        ms.Write(ftyp); ms.Write(moov); ms.Write(mdat);
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    private static string WriteEmptyBoxM4a(string path)
    {
        using var ms = new MemoryStream();
        ms.Write(MakeBox("ftyp", Encoding.ASCII.GetBytes("M4A \0\0\0\0")));
        ms.Write(MakeBox("moov", []));
        ms.Write(MakeBox("mdat", []));
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    private static byte[] BuildVorbisIdPayload(int sampleRate, int channels)
    {
        var payload = new byte[30];
        payload[0] = 1;
        Encoding.ASCII.GetBytes("vorbis", payload.AsSpan(1, 6));
        payload[11] = (byte)channels;
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(12, 4), sampleRate);
        return payload;
    }

    private static string WriteMinimalOggVorbis(string path, int sampleRate, int channels)
    {
        var comment = new byte[15];
        comment[0] = 3;
        Encoding.ASCII.GetBytes("vorbis", comment.AsSpan(1, 6));
        var setup = new byte[12];
        setup[0] = 5;
        Encoding.ASCII.GetBytes("vorbis", setup.AsSpan(1, 6));
        // Vorbis I spec §4.3.1: audio packets always have LSB 0 (packet type bit = 0).
        byte[] audioPkt = [0x00, 0x10, 0x20, 0x30, 0x40, 0x50];
        return WriteOggPages(path, [
            (0x02, 1u, 0L, BuildVorbisIdPayload(sampleRate, channels)),
            (0x00, 1u, 0L, comment),
            (0x00, 1u, 0L, setup),
            (0x04, 1u, 1024L, audioPkt)
        ]);
    }

    private static byte[] BuildOpusHeadPayload(int channels)
    {
        var payload = new byte[19];
        Encoding.ASCII.GetBytes("OpusHead", payload.AsSpan(0, 8));
        payload[8] = 1;
        payload[9] = (byte)channels;
        return payload;
    }

    private static string WriteMinimalOggOpus(string path, int channels)
        => WriteOggPages(path, [
            (0x02, 1u, 0L, BuildOpusHeadPayload(channels)),
            (0x00, 1u, 0L, Encoding.ASCII.GetBytes("OpusTags\x06\0\0\0aurora\0\0\0\0")),
            (0x04, 1u, 960L, [0xFC, 0xFF, 0xFE, 0x01, 0x02, 0x03])
        ]);

    private static string WriteOggPage(string path, byte[] payload, bool includeSecondPage)
    {
        var pages = new List<(byte HeaderType, uint Serial, long Granule, byte[] Body)> { (0x02, 1u, 0L, payload) };
        if (includeSecondPage) pages.Add((0x00, 1u, 960L, [1, 2, 3, 4, 5, 6, 7, 8]));
        return WriteOggPages(path, pages);
    }

    private static string WriteOggPages(string path, IReadOnlyList<(byte HeaderType, uint Serial, long Granule, byte[] Body)> pages)
    {
        using var ms = new MemoryStream();
        foreach (var (headerType, serial, granule, body) in pages)
        {
            var buf = new byte[27 + 1 + body.Length];
            buf[0] = (byte)'O'; buf[1] = (byte)'g'; buf[2] = (byte)'g'; buf[3] = (byte)'S';
            buf[4] = 0; // version
            buf[5] = headerType;
            BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(6, 8), granule);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(14, 4), serial);
            buf[26] = 1; // 1 segment
            buf[27] = (byte)body.Length;
            Buffer.BlockCopy(body, 0, buf, 28, body.Length);
            ms.Write(buf);
        }
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }
}
