param([switch]$Check)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$metadata = Get-Content -Raw -LiteralPath (Join-Path $repo 'docs/release.json') | ConvertFrom-Json
$version = [string]$metadata.version
if ($version -notmatch '^(\d+\.\d+\.\d+)(?:-beta\.([1-9]|[1-8][0-9]|9[0-8]))?$' -or $metadata.notes.Count -ne 4) { throw 'Invalid release metadata' }
$numericVersion = $version.Split('-')[0]
$utf8 = [Text.UTF8Encoding]::new($false)
function Sync-Text([string]$relative, [string]$text) {
    $path = Join-Path $repo $relative
    $text = $text.Replace("`r`n", "`n")
    $old = if (Test-Path -LiteralPath $path) { [IO.File]::ReadAllText($path).Replace("`r`n", "`n") } else { '' }
    if ($old -ceq $text) { return }
    if ($Check) { throw "Release metadata is out of sync: $relative" }
    [IO.File]::WriteAllText($path, $text, $utf8)
}
$projectPath = 'work/audio-studio/AuroraAudioStudio/AuroraAudioStudio.csproj'
$project = [IO.File]::ReadAllText((Join-Path $repo $projectPath))
$previous = [regex]::Match($project, '<Version>([^<]+)</Version>').Groups[1].Value
$project = [regex]::Replace($project, '<Version>[^<]+</Version>', "<Version>$version</Version>")
$project = [regex]::Replace($project, '<(FileVersion|AssemblyVersion)>[^<]+</\1>', "<`$1>$numericVersion.0</`$1>")
Sync-Text $projectPath $project
foreach ($extraProjectPath in @(
    'work/audio-studio/AuroraAudioStudio.Core/AuroraAudioStudio.Core.csproj',
    'work/audio-studio/AuroraAudioStudio.Mac/AuroraAudioStudio.Mac.csproj',
    'work/audio-studio/AuroraAudioStudio.Desktop/AuroraAudioStudio.Desktop.csproj'
)) {
    $extraProject = [IO.File]::ReadAllText((Join-Path $repo $extraProjectPath))
    Sync-Text $extraProjectPath ([regex]::Replace($extraProject, '<Version>[^<]+</Version>', "<Version>$version</Version>"))
}
$installerPath = 'work/audio-studio/AuroraAudioStudio.iss'
$installer = [IO.File]::ReadAllText((Join-Path $repo $installerPath))
Sync-Text $installerPath ([regex]::Replace($installer, '(?m)^VersionInfoVersion=.*$', "VersionInfoVersion=$numericVersion.0"))
# Do not rewrite historical stable-download instructions when preparing a beta.
$installer = [IO.File]::ReadAllText((Join-Path $repo $installerPath))
Sync-Text $installerPath ([regex]::Replace($installer, '(?m)^(\s*#define MyAppVersion )"[^"]+"', "`$1`"$version`""))
foreach ($button in @('download','changelog')) {
    $label = if ($button -eq 'download') { '下载' } else { '更新日志' }
    $width = [Math]::Max(174, 106 + $version.Length * 9)
    $versionCenter = 92 + ($width - 92) / 2
    $rightWidth = $width - 92
    Sync-Text "docs/assets/readme-button-$button.svg" @"
<svg xmlns="http://www.w3.org/2000/svg" width="$width" height="36" role="img" aria-label="$label $version"><rect width="$width" height="36" rx="8" fill="#1B2B25"/><path d="M92 0h$($rightWidth - 8)a8 8 0 0 1 8 8v20a8 8 0 0 1-8 8H92z" fill="#145B47"/><rect x="0.5" y="0.5" width="$($width - 1)" height="35" rx="7.5" fill="none" stroke="#2D4A3F"/><g font-family="Segoe UI Variable Text,Segoe UI,Microsoft YaHei UI,sans-serif" font-size="13.5" font-weight="600" text-anchor="middle"><text x="46" y="23" fill="#EDF6F2">$label</text><text x="$versionCenter" y="23" fill="#FFFFFF">$version</text></g></svg>
"@
}
$readme = [IO.File]::ReadAllText((Join-Path $repo 'README.md'))
$packages = "<!-- current-packages:start -->`n当前源码版本 / Source version: ``$version``。实际可下载的平台安装包请以[官网](https://swy2018.github.io/Aurora-Audio-Studio/#download)和 [GitHub Releases](https://github.com/swy2018/Aurora-Audio-Studio/releases) 为准。 / See the website or Releases for available platform packages.`n<!-- current-packages:end -->"
$readme = [regex]::Replace($readme, '(?s)<!-- current-packages:start -->.*?<!-- current-packages:end -->', [Text.RegularExpressions.MatchEvaluator]{ param($m) $packages })
foreach ($language in @('zh','en')) {
    $index = if ($language -eq 'zh') { 0 } else { 2 }
    $body = ($metadata.notes[$index] -split "`n" | ForEach-Object { $_ -replace '^• ', '- ' }) -join "`n"
    $pattern = '(?s)<!-- release-notes-' + $language + ':start -->.*?<!-- release-notes-' + $language + ':end -->'
    $replacement = "<!-- release-notes-${language}:start -->`n$body`n<!-- release-notes-${language}:end -->"
    $readme = [regex]::Replace($readme, $pattern, [Text.RegularExpressions.MatchEvaluator]{ param($m) $replacement })
}
$capabilityPath = Join-Path $repo 'docs/capabilities.json'
if (Test-Path -LiteralPath $capabilityPath) {
    $capabilities = [IO.File]::ReadAllText($capabilityPath) | ConvertFrom-Json
    if ($capabilities.version -ne $version) { throw 'Run the catalog export before synchronizing release metadata.' }
    $modes = @{ 'embedded-workbench'='嵌入式工作台 / Embedded'; 'native-task'='原生任务 / Native'; 'download-only'='仅下载管理 / Download only'; 'shared-runtime'='共享组件 / Runtime'; 'external-editor'='外部编辑器 / External editor' }
    $rows = @('| 模型 / Model | 操作入口 / Interface | 上游许可 / License |', '|---|---|---|')
    foreach ($model in $capabilities.models) { $rows += "| $($model.name) | $($modes[$model.mode]) | $($model.license) |" }
    $block = "<!-- model-capabilities:start -->`n<details>`n<summary>全部模型接入状态 / All model interfaces</summary>`n`n" + ($rows -join "`n") + "`n`n</details>`n<!-- model-capabilities:end -->"
    $readme = [regex]::Replace($readme, '(?s)<!-- model-capabilities:start -->.*?<!-- model-capabilities:end -->', [Text.RegularExpressions.MatchEvaluator]{ param($m) $block })
}
Sync-Text 'README.md' $readme
$note = "## $version — $($metadata.date)`n`n" + (($metadata.notes[0] -split "`n" | ForEach-Object { $_ -replace '^• ', '- ' }) -join "`n") + "`n`n" + (($metadata.notes[2] -split "`n" | ForEach-Object { $_ -replace '^• ', '- ' }) -join "`n") + "`n"
Sync-Text 'docs/release-notes.md' $note
$changelog = [IO.File]::ReadAllText((Join-Path $repo 'CHANGELOG.md')).Replace("`r`n", "`n")
# Keep historical release text intact; regenerate only the current entry.
$pattern = '(?ms)^## ' + [regex]::Escape($version) + '(?=\s|$).*?(?=^## |\z)'
if ([regex]::IsMatch($changelog, $pattern)) { $changelog = [regex]::Replace($changelog, $pattern, [Text.RegularExpressions.MatchEvaluator]{ param($m) $note + "`n" }) }
else { $changelog = [regex]::Replace($changelog, '\A(# [^\n]+)\n+', [Text.RegularExpressions.MatchEvaluator]{ param($m) $m.Groups[1].Value + "`n`n" + $note + "`n" }, 1) }
Sync-Text 'CHANGELOG.md' $changelog
Write-Output "Release $version metadata verified."
