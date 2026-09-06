param(
    [string]$Dotnet = 'dotnet',
    [string]$OutputDirectory,
    [string]$Version = '0.2.0-preview.1',
    [ValidateSet('local', 'github-prerelease')]
    [string]$DistributionChannel = 'local'
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$nativeRoot = Split-Path -Parent $PSScriptRoot
$repoRoot = Split-Path -Parent $nativeRoot
$pendingSource = @(& git -C $repoRoot status --porcelain -- DesignOps.Native)
if ($LASTEXITCODE -ne 0 -or $pendingSource.Count -gt 0) { throw 'Commit the native source checkpoint before making a versioned package.' }
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $nativeRoot ('artifacts\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
}
$resolvedOutput = [System.IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $resolvedOutput) { throw 'Output already exists; use a new directory to preserve earlier builds.' }
New-Item -ItemType Directory -Path $resolvedOutput | Out-Null
$publishPath = Join-Path $resolvedOutput 'DesignOps-Native'
Push-Location $nativeRoot
try {
    & $Dotnet publish 'src\DesignOps.App\DesignOps.App.csproj' -c Release -r win-x64 --self-contained true -o $publishPath "-p:Version=$Version" -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -p:ContinuousIntegrationBuild=true -p:RestoreLockedMode=true --disable-build-servers -m:1 -nodeReuse:false -p:UseSharedCompilation=false --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
    if (@(& git -C $repoRoot status --porcelain -- DesignOps.Native).Count -gt 0) { throw 'Publishing changed source or dependency locks; review and commit before packaging.' }
    Copy-Item -LiteralPath (Join-Path $nativeRoot 'README.md') -Destination (Join-Path $publishPath 'README.md')
    Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination (Join-Path $publishPath 'LICENSE-DesignOps.txt')
    $docsPath = Join-Path $publishPath 'docs'
    New-Item -ItemType Directory -Path $docsPath | Out-Null
    foreach ($doc in @('AHK-PARITY.md','ROADMAP.md','VOICE-BRIDGE.md','ASSISTANT-VALIDATION.md')) {
        Copy-Item -LiteralPath (Join-Path $repoRoot ('docs/' + $doc)) -Destination (Join-Path $docsPath $doc)
    }
    Copy-Item -LiteralPath (Join-Path $repoRoot ("docs/releases/v$Version.md")) -Destination (Join-Path $docsPath 'RELEASE-NOTES.md')
    $voicePath = Join-Path $publishPath 'voice-sidecar'
    New-Item -ItemType Directory -Path $voicePath | Out-Null
    $voiceAllowlist = @('backend.py','requirements-voice.txt','README.md','.env.example')
    foreach ($voiceFile in $voiceAllowlist) {
        Copy-Item -LiteralPath (Join-Path $nativeRoot ('voice-sidecar/' + $voiceFile)) -Destination (Join-Path $voicePath $voiceFile)
    }
    $dotnetCommand = Get-Command $Dotnet -ErrorAction Stop
    $dotnetDirectory = Split-Path -Parent $dotnetCommand.Source
    foreach ($noticeFile in @('LICENSE.txt','ThirdPartyNotices.txt')) {
        $noticeSource = Join-Path $dotnetDirectory $noticeFile
        if (Test-Path -LiteralPath $noticeSource) {
            Copy-Item -LiteralPath $noticeSource -Destination (Join-Path $publishPath ('DOTNET-' + $noticeFile))
        } else { throw ('Missing runtime notice from build SDK: ' + $noticeFile) }
    }
    foreach ($required in @('DesignOps.App.exe','DesignOps.App.dll','coreclr.dll','hostfxr.dll','PresentationFramework.dll')) {
        if (-not (Test-Path -LiteralPath (Join-Path $publishPath $required))) { throw ('Required self-contained file missing: ' + $required) }
    }
    $forbiddenFiles = @(Get-ChildItem -LiteralPath $publishPath -Recurse -File | Where-Object {
        $relative = [System.IO.Path]::GetRelativePath($publishPath, $_.FullName).Replace('\','/')
        $allowedVoice = $relative -in @('voice-sidecar/backend.py','voice-sidecar/.env.example')
        -not $allowedVoice -and ($_.Name -like '.env*' -or $_.Name -in @('settings.ini','settings.json','assistant.json','library.json','credentials.dpapi.json','prompt-buffer.md') -or $_.Extension -in @('.py','.ahk','.log','.pdb','.wav'))
    })
    if ($forbiddenFiles.Count -gt 0) { throw 'Unexpected local/runtime/debug files in package' }
    $signature = Get-AuthenticodeSignature -LiteralPath (Join-Path $publishPath 'DesignOps.App.exe')
    $revision = & git -C $repoRoot rev-parse HEAD
    $sourceFiles = @(@(Get-ChildItem -LiteralPath (Join-Path $nativeRoot 'src') -Recurse -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }) + @(foreach ($voiceFile in $voiceAllowlist) { Get-Item -LiteralPath (Join-Path $nativeRoot ('voice-sidecar/' + $voiceFile)) }) | Sort-Object FullName)
    $sourceManifest = foreach ($sourceFile in $sourceFiles) {
        [pscustomobject]@{Path=[System.IO.Path]::GetRelativePath($nativeRoot,$sourceFile.FullName).Replace('\','/');SHA256=(Get-FileHash -LiteralPath $sourceFile.FullName -Algorithm SHA256).Hash}
    }
    $sourceManifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $resolvedOutput 'source-manifest.json') -Encoding utf8
    [pscustomobject]@{Version=$Version;Platform='win-x64';SelfContained=$true;OptionalVoiceRequires='Python environment, audio device and cloud provider configuration';SourceCommit=$revision;AuthenticodeStatus=[string]$signature.Status;DistributionChannel=$DistributionChannel;Created=(Get-Date -Format o)} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $publishPath 'release-info.json') -Encoding utf8
    $fileManifest = foreach ($publishedFile in (Get-ChildItem -LiteralPath $publishPath -Recurse -File | Sort-Object FullName)) {
        [pscustomobject]@{Path=[System.IO.Path]::GetRelativePath($publishPath,$publishedFile.FullName).Replace('\','/');Bytes=$publishedFile.Length;SHA256=(Get-FileHash -LiteralPath $publishedFile.FullName -Algorithm SHA256).Hash}
    }
    $fileManifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $publishPath 'SHA256-MANIFEST.json') -Encoding utf8
    $zipPath = Join-Path $resolvedOutput ("DesignOps-Native-$Version-win-x64.zip")
    Compress-Archive -LiteralPath $publishPath -DestinationPath $zipPath -CompressionLevel Optimal
    $zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    ($zipHash + '  ' + (Split-Path -Leaf $zipPath)) | Set-Content -LiteralPath ($zipPath + '.sha256') -Encoding ascii
    [pscustomobject]@{Zip=$zipPath;SHA256=$zipHash;Files=@($fileManifest).Count;AuthenticodeStatus=[string]$signature.Status} | ConvertTo-Json
} finally { Pop-Location }
