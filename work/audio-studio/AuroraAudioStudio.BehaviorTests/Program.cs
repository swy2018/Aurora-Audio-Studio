using System.Reflection;
using System.Text.Json;
using AuroraAudioStudio.Models;
using AuroraAudioStudio.Services;

if (args.FirstOrDefault() == "--stdin-fixture") { ProcessLaunchRegression.RunFixture(); return; }
if (args.FirstOrDefault() == "--cancel-leaf") { await Task.Delay(TimeSpan.FromMinutes(2)); return; }
if (args.FirstOrDefault() == "--cancel-tree") { await ProcessCancellationRegression.FixtureAsync(args[1]); return; }
if (args.FirstOrDefault() == "--process-cancel") { await ProcessCancellationRegression.RunAsync(args.ElementAtOrDefault(1), args.ElementAtOrDefault(2)); return; }
if (args.FirstOrDefault() == "--bootstrap-tools") { await BootstrapIntegration.RunAsync(args[1], args[2]); return; }
if (args.FirstOrDefault() == "--first-install") { await BootstrapIntegration.InstallModelAsync(args[1], args[2]); return; }
if (args.FirstOrDefault() == "--bootstrap-regression") { await BootstrapRegression.RunAsync(); return; }
if (args.FirstOrDefault() == "--process-launch") { await ProcessLaunchRegression.RunAsync(); return; }
if (args.FirstOrDefault() == "--log-fixture")
{
    Console.OutputEncoding = System.Text.Encoding.UTF8;
    Console.WriteLine("Starting upstream fixture Ω {0}");
    Console.Error.WriteLine(@"Traceback fixture C:\源音频\voice.wav");
    if (args[1] == "wait") await Task.Delay(TimeSpan.FromSeconds(30));
    Environment.ExitCode = args[1] == "fail" ? 23 : 0;
    return;
}
if (args.FirstOrDefault() == "--runtime-copy") { await RuntimeCopyRegression.RunAsync(); return; }
if (args.FirstOrDefault() == "--output-integrity") { OutputIntegrityRegression.Run(); return; }
if (args.FirstOrDefault() == "--storage") { await StorageRegression.RunAsync(); return; }
if (args.FirstOrDefault() == "--release-210") { await Release210Regression.RunAsync(); return; }
if (args.FirstOrDefault() == "--source-targets")
{
    var sourceSettings = new SettingsService(Path.GetFullPath(args[1]));
    var sourceUpdater = new ModelUpdateService(new ModelCatalogService(sourceSettings), sourceSettings);
    foreach (var id in new[] { "roformer", "yourmt3" })
        Console.WriteLine(JsonSerializer.Serialize(await sourceUpdater.ResolvePackageSourceAsync(ModelUpdateService.PackageSourceRepository(id)!, default)));
    return;
}
if (args.FirstOrDefault() == "--score") { ScoreRegression.Run(args.ElementAtOrDefault(1)); return; }
if (args.FirstOrDefault() == "--basic-onnx-package")
{
    var packageSettings = new SettingsService(Path.GetFullPath(args[1]));
    using var directClient = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromMinutes(5) };
    var packageUpdater = new ModelUpdateService(new ModelCatalogService(packageSettings), packageSettings, directClient, directClient);
    await packageUpdater.EnsureBasicPitchOnnxWheelAsync(null, CancellationToken.None);
    Console.WriteLine(packageUpdater.BasicPitchOnnxWheelPath);
    return;
}
if (args.FirstOrDefault() == "--review") { await ReviewRegression.RunAsync(); return; }
if (args.FirstOrDefault() == "--workspace") { await WorkspaceRegression.RunAsync(); return; }
if (args.FirstOrDefault() == "--library-benchmark") { await WorkspaceRegression.BenchmarkAsync(args[1]); return; }
if (args.FirstOrDefault() == "--media-input") { await WorkspaceRegression.ProbeRealAsync(args[1]); return; }

if (args.FirstOrDefault() == "--maintenance") { await MaintenanceRegression.RunAsync(); return; }
if (args.FirstOrDefault() == "--engine") { await EngineIntegration.RunAsync(args.Skip(1).ToArray()); return; }
if (args.FirstOrDefault() == "--catalog") { CatalogExport.Run(args[1], args.Contains("--check")); return; }
if (args.FirstOrDefault() == "--strings") { LocalizationAudit.Run(args[1]); return; }
if (args.FirstOrDefault() == "--workbench-config")
{
    if (!WorkbenchReadiness.IsReady(File.ReadAllText(args[1]), "this-launch")) throw new Exception("Real Gradio config rejected");
    Console.WriteLine("PASS real Gradio config consumed by C# readiness policy"); return;
}
if (args.FirstOrDefault() == "--provision") { await ProvisionIntegration.RunAsync(args[1], args[2], args[3]); return; }

var root = Path.Combine(Path.GetTempPath(), "Aurora-BehaviorTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var passed = 0;
void Check(bool value, string name) { if (!value) throw new Exception(name); passed++; Console.WriteLine("PASS " + name); }
void Fixture(string path, string content = "fixture") { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, content); }
var settings = new SettingsService(Path.Combine(root, "state"));
var queue = new TaskQueueService(settings);
var waiting = queue.Create("project", "waiting", "subtitles", "sample.wav", "whisper-small", sourceLanguage: "ja");
var recovered = new TaskQueueService(settings);
Check(recovered.Items.Single().Status == AuroraTaskStates.Interrupted && recovered.Items.Single().CanRetry, "waiting task becomes recoverable after restart");
Check(recovered.Items.Single().SourceLanguage == "ja", "source language survives restart");
settings.Current.TaskHistoryLimit = 20;
for (var i = 0; i < 25; i++) queue.Create("project", "queued " + i, "subtitles", "sample.wav", "whisper-small");
Check(queue.Items.Count == 26 && queue.Items.Any(x => x.Id == waiting.Id), "active tasks never trimmed by history limit");
var complete = new AuroraTaskRecord { Status = AuroraTaskStates.Completed, Progress = 1, Stage = "complete" };
using var reportAttempt = new CancellationTokenSource();
var attempts = (Dictionary<string, (CancellationTokenSource Source, Task? Callbacks)>)typeof(TaskQueueService).GetField("cancellations", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(queue)!;
attempts[complete.Id] = (reportAttempt, null);
typeof(TaskQueueService).GetMethod("Report", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(queue, [complete, reportAttempt, new TaskExecutionProgress(.7, "stale")]);
Check(complete.Progress == 1 && complete.Stage == "complete", "late progress cannot mutate a completed task");
attempts.Remove(complete.Id);
settings.Current.SafeMode = true;
var called = false;
var safeTask = queue.Create("p", "safe retry", "subtitles", "sample.wav", "whisper-small");
var safeResult = await queue.RunAsync(safeTask, (_, _) => { called = true; return Task.FromResult(new OperationResult(true, "unexpected")); });
Check(!safeResult.Success && !called, "safe mode rejects queued work and retries");
var backend = new BackendService(settings);
Check(!(await backend.StartWorkbenchAsync("voice", "qwen3-tts-base", "zh-CN")).Success, "safe mode is enforced at backend entry");
settings.Current.SafeMode = false;
queue.Pause();
var canceled = queue.Create("p", "cancel while paused", "subtitles", "sample.wav", "whisper-small");
var pending = queue.RunAsync(canceled, (_, _) => { called = true; return Task.FromResult(new OperationResult(true, "unexpected")); });
await queue.CancelAsync(canceled.Id);
Check(!(await pending).Success && canceled.Status == AuroraTaskStates.Canceled && !called, "cancel paused task never runs delegate");
queue.Resume();
var outputs = new[] { Path.Combine(root, "only-this.mid") };
var finished = queue.Create("p", "finish", "transcription", "sample.wav", "transkun", "quality", "auto", "multi-stem");
await queue.RunAsync(finished, (_, _) => Task.FromResult(new OperationResult(true, "ok", root, Outputs: outputs, Device: "cuda")));
Check(finished.OutputFiles.SequenceEqual(outputs) && finished.Device == "cuda" && finished.TrackMode == "multi-stem", "task stores explicit output manifest and execution parameters");

var target = Path.Combine(root, "downloads", "model");
ModelInstallTransaction.Prepare(target, "model:revision-a");
var partial = Path.Combine(ModelInstallTransaction.StagingPath(target), "weights.partial"); Fixture(partial);
ModelInstallTransaction.Prepare(target, "model:revision-a");
Check(File.Exists(partial), "same revision resumes without discarding partial data");
ModelInstallTransaction.Prepare(target, "model:revision-b");
Check(!File.Exists(partial) && Directory.EnumerateDirectories(Path.GetDirectoryName(target)!, "*.abandoned-*").Any(), "different revision is isolated while retaining old partial data");
Fixture(Path.Combine(target, "version"), "old"); Fixture(Path.Combine(ModelInstallTransaction.StagingPath(target), "version"), "new");
ModelInstallTransaction.Commit(target);
Check(File.ReadAllText(Path.Combine(target, "version")) == "new", "commit promotes verified candidate");
Check(ModelInstallTransaction.RestorePrevious(target) && File.ReadAllText(Path.Combine(target, "version")) == "old", "rollback restores old candidate");

var logical = Path.Combine(root, "logical-env"); var runtime = RuntimeEnvironment.CreateCandidate(root);
Fixture(Path.Combine(logical, "Scripts", "python.exe")); Fixture(Path.Combine(runtime, "Scripts", "python.exe"));
RuntimeEnvironment.Activate(logical, runtime);
Check(RuntimeEnvironment.Resolve(logical) == runtime && File.Exists(Path.Combine(logical, "Scripts", "python.exe")), "environment activation leaves original files and candidate paths unchanged");
Check(RuntimeEnvironment.Rollback(logical) && RuntimeEnvironment.Resolve(logical) == logical, "environment rollback restores original path without moving Python");
var ace = new ModelDefinition("ace-step", "ACE", "music", "ACE-Step-1.5", @"acestep\acestep_v15_pipeline.py", "GitHub", "github-release-git");
var staging = Path.Combine(root, "new-install.aurora-staging"); Fixture(Path.Combine(staging, ace.Marker)); Fixture(Path.Combine(staging, ".venv", "Scripts", "python.exe"));
// Match names accepted by ACE's actual loader, not an arbitrary nonempty .bin file.
foreach (var folder in new[] { "acestep-v15-turbo", "acestep-v15-xl-turbo", "acestep-5Hz-lm-1.7B", "Qwen3-Embedding-0.6B", "vae" }) Fixture(Path.Combine(staging, "checkpoints", folder, "model.safetensors"));
Check(ModelHealthPolicy.MissingRequirements(ace, root, staging).Count == 0 && !ModelHealthPolicy.IsReady(ace, root), "first-install validation evaluates explicit staging root");
Check(!SettingsPathValidator.TryValidate("relative", "relative", "relative", out _), "relative settings paths rejected");

var runA = ArtifactValidator.CreateRunDirectory(root, "outputs", "same.wav"); var runB = ArtifactValidator.CreateRunDirectory(root, "outputs", "same.wav");
Check(runA != runB, "identical source names get separate output directories");
var noResultRejected = false; try { ArtifactValidator.Collect("transcription", runA); } catch (InvalidDataException) { noResultRejected = true; }
Check(noResultRejected, "exit without output cannot produce a successful artifact collection");
Fixture(Path.Combine(root, "failed.log"));
var resolve = typeof(ProjectService).GetMethod("ResolveArtifacts", BindingFlags.Static | BindingFlags.NonPublic)!;
Check(((IReadOnlyList<string>)resolve.Invoke(null, [new AuroraTaskRecord { Status = AuroraTaskStates.Failed, OutputPath = Path.Combine(root, "failed.log") }])!).Count == 0, "failure logs never enter the results library");
Fixture(Path.Combine(runA, "ours.mid")); Fixture(Path.Combine(runA, "unrelated.mid"));
var owned = new AuroraTaskRecord { Status = AuroraTaskStates.Completed, OutputPath = runA, OutputFiles = [Path.Combine(runA, "ours.mid")] };
Check(((IReadOnlyList<string>)resolve.Invoke(null, [owned])!).SequenceEqual(owned.OutputFiles), "only explicit task-owned files are registered");
var emptyMidi = Path.Combine(root, "empty.mid");
File.WriteAllBytes(emptyMidi, Convert.FromHexString("4D546864000000060000000100604D54726B0000000400FF2F00"));
var rejectedEmptyMidi = false; try { ArtifactValidator.Validate(emptyMidi); } catch (InvalidDataException) { rejectedEmptyMidi = true; }
Check(rejectedEmptyMidi, "empty MIDI is not a successful transcription");
var noteMidi = Path.Combine(root, "note.mid");
File.WriteAllBytes(noteMidi, Convert.FromHexString("4D546864000000060000000100604D54726B0000000C00903C6460803C0000FF2F00"));
ArtifactValidator.Validate(noteMidi);
Check(ArtifactValidator.MidiNoteCount(noteMidi) == 1, "MIDI validation counts real note events");
Fixture(Path.Combine(root, "bad.srt"), "1\n00:00:03,000 --> 00:00:01,000\nBad\n");
var rejectedTimeline = false; try { ArtifactValidator.Validate(Path.Combine(root, "bad.srt")); } catch (InvalidDataException) { rejectedTimeline = true; }
Check(rejectedTimeline, "subtitle edits reject reversed timestamps");
var progressTask = new AuroraTaskRecord { Status = AuroraTaskStates.Running };
var changes = 0; queue.Changed += (_, _) => changes++;
attempts[progressTask.Id] = (reportAttempt, null);
for (var i = 0; i < 1000; i++) typeof(TaskQueueService).GetMethod("Report", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(queue, [progressTask, reportAttempt, new TaskExecutionProgress(.3, "progress")]);
Check(changes == 0 && progressTask.Stage == "progress", "frequent progress does not rebuild the task and project lists");
attempts.Remove(progressTask.Id);
Check(!RuntimeEnvironment.CanRollback(Path.Combine(root, "no-backup")), "rollback unavailable without a retained version");
settings.Current.Language = "en-US";
var catalog = new ModelCatalogService(settings);
Check(catalog.Definitions.Where(x => !x.IsRunnable).All(x => catalog.GetStates().First(s => s.Id == x.Id).Status == "Download and manage only · no generation" || x.Id is "subtitle-edit" or "faster-whisper" or "qwen3-forced-aligner"), "download-only components explicitly disclose that generation is unavailable");
var localization = new LocalizationService(settings);
var originalOutput = settings.Current.OutputRoot;
Check(settings.TrySetLanguage("ja-JP", out _) && new SettingsService(settings.AppDataRoot).Current.Language == "ja-JP", "language selection persists immediately without the full settings form");
Check(settings.TrySetLanguage("zh-CN", out _) && new SettingsService(settings.AppDataRoot).Current.Language == "zh-CN" && settings.Current.OutputRoot == originalOutput, "Japanese returns to Chinese without changing storage settings");
Check(!settings.TrySetLanguage("unsupported", out _) && settings.Current.Language == "zh-CN", "invalid language cannot replace the current selection");
settings.TrySetLanguage("en-US", out _);
Check(localization.Translations.All(x => x.Length == 4 && x.All(text => !string.IsNullOrWhiteSpace(text))), "every native translation supplies all four languages");
Check(catalog.GetStates().All(x => !System.Text.RegularExpressions.Regex.IsMatch(x.License, "[\\p{IsCJKUnifiedIdeographs}]")) && catalog.GetStates().Single(x => x.Id == "f5-tts").License.Contains("CC-BY-NC-4.0"), "license labels are localized and F5 model weights retain their noncommercial condition");
Check(localization.Translate("已连接 Qwen3-TTS · 声音克隆") == "Connected to Qwen3-TTS · Voice cloning", "dynamic model status translates descriptors without changing engine names");
Check(localization.Translate("已是最新日期版 2026-09-05") == "Latest dated version: 2026-09-05", "dated update status uses localized template");
settings.Current.LocalAiRoot = Path.Combine(root, "model-health");
var piano = catalog.Find("piano")!;
Fixture(Path.Combine(settings.Current.LocalAiRoot, piano.RelativeRoot, piano.Marker));
Check(!catalog.IsInstalled(piano), "piano weights alone cannot advertise a runnable engine");
var pianoRuntime = Path.Combine(settings.Current.LocalAiRoot, "AudioTools", "piano-env");
Fixture(Path.Combine(pianoRuntime, "Scripts", "python.exe"));
catalog.RecordSuccessfulRun("piano", "cuda");
Check(catalog.GetStates().Single(x => x.Id == "piano").Status == "Short sample completed", "successful run records its runtime identity");
Directory.CreateDirectory(Path.Combine(pianoRuntime, "Lib", "site-packages", "torch-2.8.0.dist-info"));
Check(catalog.GetStates().Single(x => x.Id == "piano").Status == "Files present · execution not yet verified", "changing a shared runtime invalidates prior execution verification");
var vocals = catalog.Find("roformer-vocals")!;
Fixture(Path.Combine(settings.Current.LocalAiRoot, vocals.RelativeRoot, vocals.Marker));
Check(!catalog.IsInstalled(vocals), "vocals weights require the shared separation launcher");
var ffmpeg = Path.Combine(settings.Current.LocalAiRoot, "Faster-Whisper-XXL", "Faster-Whisper-XXL", "ffmpeg.exe");
Fixture(ffmpeg);
Check(AudioRuntime.FindFfmpeg(settings.Current.LocalAiRoot) == (BundledTools.Find("ffmpeg") ?? ffmpeg), "application-bundled or legacy FFmpeg has deterministic precedence over PATH");
var cleanInfo = new System.Diagnostics.ProcessStartInfo("python");
cleanInfo.Environment["PYTHONHOME"] = "C:\\polluted";
cleanInfo.Environment["PYTHONPATH"] = "C:\\polluted";
cleanInfo.Environment["VIRTUAL_ENV"] = "C:\\polluted";
BundledTools.Configure(cleanInfo);
Check(!cleanInfo.Environment.ContainsKey("PYTHONHOME") && !cleanInfo.Environment.ContainsKey("PYTHONPATH") && !cleanInfo.Environment.ContainsKey("VIRTUAL_ENV"), "BundledTools.Configure clears inherited Python virtual environment variables");
var loc = new LocalizationService(settings);
settings.Current.Language = "en-US";
Check(loc.Translate("首页") == "Home" && loc.Translate("Home") == "Home", "LocalizationService translates phrases with precompiled lookup");
settings.Current.Language = "zh-CN";
Check(loc.Translate("Home") == "首页", "LocalizationService reverse-translates English phrases to Simplified Chinese");
var stemDir = Path.Combine(root, "stems");
Fixture(Path.Combine(stemDir, "vocals.wav"), "RIFF");
Fixture(Path.Combine(stemDir, "drums.wav"), "RIFF");
var discoveredStems = StemMixerHtml.DiscoverSiblingStems(Path.Combine(stemDir, "vocals.wav"));
Check(discoveredStems.Count == 2, "StemMixerHtml discovers sibling audio stems in the output directory");
var twoStemFiltered = StemMixerHtml.FilterPlaybackStems(["song_vocals.wav", "song_instrumental.wav"]);
var sixStemFiltered = StemMixerHtml.FilterPlaybackStems(["song_vocals.wav", "song_drums.wav", "song_bass.wav", "song_instrumental.wav"]);
Check(twoStemFiltered.Count == 2 && sixStemFiltered.Count == 3 && sixStemFiltered.All(p => !p.Contains("_instrumental", StringComparison.OrdinalIgnoreCase)), "StemMixerHtml keeps instrumental in two-stem mode and excludes aggregate mix in multi-stem mode");
var mixerHtml = StemMixerHtml.Render("Test <Mix>", [new StemTrack("vocals</script>", new Uri("http://127.0.0.1:9999/tok/1"))], true, "en-US");
Check(mixerHtml.Contains("Test &lt;Mix&gt;", StringComparison.Ordinal) && !mixerHtml.Contains("</script>\"", StringComparison.Ordinal) && mixerHtml.Contains("decodeAudioData", StringComparison.Ordinal), "StemMixerHtml renders escaped offline Web Audio mixer HTML");
var demoArrangement = new ScoreArrangement(
    [new ArrangedPart("Piano", MidiScore.Instruments[0], [new ArrangedNote(0, 480, 60, 100, 1), new ArrangedNote(480, 480, 64, 100, 1)], 0, 0)],
    [new ScoreTempo(0, 500000), new ScoreTempo(480, 600000)],
    new ScoreOptions());
var scoreHtml = ScorePreviewHtml.Render(demoArrangement, null, false, "zh-CN");
Check(scoreHtml.Contains("交互式乐谱与钢琴卷帘预览", StringComparison.Ordinal) && scoreHtml.Contains("Piano", StringComparison.Ordinal) && scoreHtml.Contains("scheduleSynthWindow", StringComparison.Ordinal) && scoreHtml.Contains("tickToSec", StringComparison.Ordinal), "ScorePreviewHtml renders localized interactive piano-roll HTML with multi-tempo Web Audio synth fallback");
var cancelRegister = queue.Create("p", "cancel-register", "subtitles", "sample.wav", "whisper-small");
await queue.CancelAsync(cancelRegister.Id);
Check(!queue.RegisterCompleted(cancelRegister, [noteMidi], "p", "cpu"), "RegisterCompleted refuses to overwrite a canceled task");
var dupTask = queue.Create("p", "dup-run", "transcription", "sample.wav", "transkun");
var dupStarted = new TaskCompletionSource();
var dupGate = new TaskCompletionSource();
var dupRun1 = queue.RunAsync(dupTask, async (_, _) => { dupStarted.SetResult(); await dupGate.Task; return new OperationResult(true, "ok", root, Outputs: [noteMidi]); });
await dupStarted.Task;
var dupRun2 = await queue.RunAsync(dupTask, (_, _) => Task.FromResult(new OperationResult(true, "unexpected")));
dupGate.SetResult();
await dupRun1;
Check(!dupRun2.Success && dupTask.Status == AuroraTaskStates.Completed, "TaskQueueService rejects duplicate execution on an already active task");
var watcherOut = Path.Combine(root, "flash-out");
var watcherReceipts = Path.Combine(root, "flash-receipts");
Directory.CreateDirectory(watcherOut);
using (var watcher = new NativeWorkbenchOutputWatcher(watcherOut, watcherReceipts, "music", "ace-music-flash", "cuda", "2026.12.25"))
{
    var flashWav = Path.Combine(watcherOut, "song.wav");
    using (var bw = new BinaryWriter(File.Create(flashWav)))
    {
        bw.Write("RIFF"u8); bw.Write(44); bw.Write("WAVEfmt "u8);
        bw.Write(16); bw.Write((short)1); bw.Write((short)1); bw.Write(8000); bw.Write(16000); bw.Write((short)2); bw.Write((short)16);
        bw.Write("data"u8); bw.Write(8); bw.Write(new byte[8]);
    }
    watcher.ScanOnce(requireStability: false);
    var emitted = Directory.GetFiles(watcherReceipts, "*.json");
    Check(emitted.Length == 1 && File.ReadAllText(emitted[0]).Contains("ace-music-flash", StringComparison.Ordinal), "NativeWorkbenchOutputWatcher emits a valid WorkbenchReceipt for new generated audio");
}
var rootSwitchSettings = new SettingsService(Path.Combine(root, "root-switch"));
var rootA = Path.Combine(root, "projects-a");
var rootB = Path.Combine(root, "projects-b");
Directory.CreateDirectory(rootA); Directory.CreateDirectory(rootB);
rootSwitchSettings.Current.ProjectsRoot = rootA;
var rootSwitchProjects = new ProjectService(rootSwitchSettings);
var projA = await rootSwitchProjects.CreateAsync("transcription", "", "transkun");
Check(rootSwitchProjects.Find(projA.Id) is not null, "ProjectService finds project in active ProjectsRoot");
rootSwitchSettings.Current.ProjectsRoot = rootB;
Check(rootSwitchProjects.Find(projA.Id) is null, "ProjectService clears stale idPathIndex after ProjectsRoot changes");
var obsQueue = new TaskQueueService(rootSwitchSettings);
Check(obsQueue.ObserveWorkbench("wb-1", "voice", "qwen3-tts-custom", 123, "inst-a", 1, "running", "go", "/logs/a.log"), "ObserveWorkbench records initial log path");
Check(!obsQueue.ObserveWorkbench("wb-1", "voice", "qwen3-tts-custom", 456, "inst-b", 2, "running", "other", "/logs/b.log"), "ObserveWorkbench rejects mismatched instance");
Check(obsQueue.Items.Single(x => x.Id == "wb-1").LogPath == "/logs/a.log", "Stale workbench instance cannot overwrite existing task LogPath");
var wbTaskId = Guid.NewGuid().ToString("N");
Check(obsQueue.ObserveWorkbench(wbTaskId, "voice", "qwen3-tts-custom", 123, "inst-c", 1, "saving", "saving", "/logs/c.log"), "ObserveWorkbench creates live workbench task");
await obsQueue.CancelAsync(wbTaskId);
rootSwitchSettings.Current.TaskHistoryLimit = 20;
for (var i = 0; i < 25; i++)
{
    var filler = obsQueue.Create("p", "trim-" + i, "subtitles", "sample.wav", "whisper-small");
    obsQueue.RegisterCompleted(filler, [noteMidi], "p", "cpu");
}
Check(!obsQueue.Items.Any(x => x.Id == wbTaskId), "Canceled workbench task is genuinely evicted by history trim");
Check(obsQueue.IsWorkbenchTaskCanceled(wbTaskId), "Evicted canceled workbench task persists in terminal index");
var obsQueueReloaded = new TaskQueueService(rootSwitchSettings);
Check(!obsQueueReloaded.Items.Any(x => x.Id == wbTaskId) && obsQueueReloaded.IsWorkbenchTaskCanceled(wbTaskId), "Evicted canceled workbench task remains canceled across restart");
var lateReceiptDir = Path.Combine(rootSwitchSettings.AppDataRoot, "WorkbenchReceipts");
Directory.CreateDirectory(lateReceiptDir);
var lateWav = Path.Combine(rootSwitchSettings.Current.OutputRoot, "late-canceled.wav");
Directory.CreateDirectory(rootSwitchSettings.Current.OutputRoot);
using (var bw = new BinaryWriter(File.Create(lateWav)))
{
    bw.Write("RIFF"u8); bw.Write(44); bw.Write("WAVEfmt "u8);
    bw.Write(16); bw.Write((short)1); bw.Write((short)1); bw.Write(8000); bw.Write(16000); bw.Write((short)2); bw.Write((short)16);
    bw.Write("data"u8); bw.Write(8); bw.Write(new byte[8]);
}
var lateReceiptId = Guid.NewGuid().ToString("N");
File.WriteAllText(Path.Combine(lateReceiptDir, lateReceiptId + ".json"), JsonSerializer.Serialize(new { id = lateReceiptId, taskId = wbTaskId, feature = "voice", modelId = "qwen3-tts-custom", path = lateWav, device = "cuda" }));
var lateImporter = new WorkbenchResultService(rootSwitchSettings, new ProjectService(rootSwitchSettings), obsQueueReloaded, new ModelCatalogService(rootSwitchSettings));
Check(await lateImporter.ImportAsync() == 0 && new ProjectService(rootSwitchSettings).Find(wbTaskId) is null, "Late receipt for trimmed canceled task is rejected after restart");
var multiId = Guid.NewGuid().ToString("N");
var r1Outcome = obsQueueReloaded.TryBeginWorkbenchCompletion(multiId, multiId, "multi", "voice", "qwen3-tts-custom", [noteMidi], "cuda", out var multiTask, out var multiSnap1);
Check(r1Outcome == WorkbenchCommitOutcome.Committed && multiTask is not null && multiSnap1 is not null, "First artifact completion commits cleanly");
var origCompletedAt = multiTask!.CompletedAt;
var r2Outcome = obsQueueReloaded.TryBeginWorkbenchCompletion(multiId, multiId, "multi", "voice", "qwen3-tts-custom", [noteMidi, emptyMidi], "cuda", out var multiTask2, out var multiSnap2);
Check(r2Outcome == WorkbenchCommitOutcome.Committed && multiTask2 is not null && multiSnap2 is not null && multiTask2.OutputFiles.Count == 2, "Second artifact updates task outputs");
obsQueueReloaded.RollbackWorkbenchCompletion(multiTask2!, multiSnap2!);
Check(multiTask2!.Status == AuroraTaskStates.Completed && multiTask2.OutputFiles.Count == 1 && multiTask2.OutputFiles[0] == noteMidi && multiTask2.CompletedAt == origCompletedAt, "Rolling back second artifact preserves first artifact outputs and timestamp");
var flashModel = catalog.Find("ace-music-flash")!;
Check(flashModel.IsDefault && flashModel.IsRunnable && flashModel.Feature == "music", "ACE Music V1 Flash is registered as the default runnable music engine");
var flashPlan = ModelInstallPlanner.Create(flashModel, settings.Current.LocalAiRoot);
Check(flashPlan.EstimatedDownload == "≈ 14 GB" && flashPlan.RecommendedFreeSpace == "≈ 28 GB", "ACE Music V1 Flash install planner reports accurate download and free-space budget");
var flashDir = Path.Combine(settings.Current.LocalAiRoot, flashModel.RelativeRoot);
Fixture(Path.Combine(flashDir, "acemusic.exe"), "MZ");
Check(!catalog.IsInstalled(flashModel), "acemusic.exe alone without model weights is not reported ready");
Fixture(Path.Combine(flashDir, "models", "dit", "weights.safetensors"), "weights");
Check(catalog.IsInstalled(flashModel), "ACE Music V1 Flash becomes ready when acemusic.exe and weights are present");
var snapshotJson = """{"schemaVersion":1,"releases":[{"tag_name":"v2.2.0-beta.2","draft":false,"prerelease":true,"assets":[{"name":"Aurora-Audio-Studio-2.2.0-beta.2-Setup-x64.exe","browser_download_url":"https://github.com/swy2018/Aurora-Audio-Studio/releases/download/v2.2.0-beta.2/Aurora-Audio-Studio-2.2.0-beta.2-Setup-x64.exe"},{"name":"Aurora-Audio-Studio-2.2.0-beta.2-Setup-x64.exe.sha256","browser_download_url":"https://github.com/swy2018/Aurora-Audio-Studio/releases/download/v2.2.0-beta.2/Aurora-Audio-Studio-2.2.0-beta.2-Setup-x64.exe.sha256"}]}]}""";
Check(WindowsReleasePolicy.Select(snapshotJson, "beta")?.TagName == "v2.2.0-beta.2", "WindowsReleasePolicy parses release-assets.json snapshot fallback on GitHub API rate limit");
Check(!UpdateRelaunch.HasRedirectionTrustEnforced(), "Normal desktop process does not have Inno Setup RedirectionGuard enforced");
Console.WriteLine($"Behavior checks passed: {passed}. Isolated evidence: {root}");
await MaintenanceRegression.RunAsync();
await FunctionRegression.RunAsync();
await FirstBatchRegression.RunAsync();
await AppRollbackRegression.RunAsync();
await RuntimeCopyRegression.RunAsync();
OutputIntegrityRegression.Run();
await StorageRegression.RunAsync();
await WorkspaceRegression.RunAsync();
await ReviewRegression.RunAsync();
await ProcessLaunchRegression.RunAsync();
await BootstrapRegression.RunAsync();
await ProcessCancellationRegression.RunAsync();
await Release210Regression.RunAsync();
ScoreRegression.Run();
await PackageSourceRegression.RunAsync();
await Release240Regression.RunAsync();
