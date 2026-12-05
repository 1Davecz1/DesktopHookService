param(
    [Parameter(Mandatory)][string]$Compiler,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\artifacts'),
    [string]$AuditPrivateRoot,
    [string]$SignTool,
    [string]$CertificateThumbprint,
    [string]$TimestampUrl
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$stage = Join-Path ([IO.Path]::GetTempPath()) ('DhsRelease-' + [guid]::NewGuid().ToString('N'))
$client = Join-Path $stage 'client'
$server = Join-Path $stage 'server'
$output = [IO.Path]::GetFullPath($OutputDirectory)
$signing = $SignTool -or $CertificateThumbprint -or $TimestampUrl
if ($signing -and !($SignTool -and $CertificateThumbprint -and $TimestampUrl)) {
    throw 'Set all three signing arguments or omit all three.'
}
New-Item -ItemType Directory -Path $client, "$server\lib", $output -Force | Out-Null

dotnet publish "$root\Source\DesktopHookService\DesktopHookService.csproj" -c Release -r win-x64 --self-contained false -o $client /p:DebugType=None /p:DebugSymbols=false
if ($LASTEXITCODE) { throw 'Client publish failed.' }
$expected = @('DesktopHookService.exe','DesktopHookService.dll','DesktopHookService.deps.json',
    'DesktopHookService.runtimeconfig.json','Microsoft.Windows.SDK.NET.dll','WinRT.Runtime.dll')
if (Compare-Object @($expected | Sort-Object) @(Get-ChildItem -LiteralPath $client -Force -Name | Sort-Object)) {
    throw 'Publish output does not match the reviewed client file list.'
}
$serverFiles = @('server.js','package.json','start.bat','lib\basic.js','lib\cli.js',
    'lib\codex-relay-instructions.txt','lib\crypto.js','lib\diagnostics.js','lib\env.js',
    'lib\files.js','lib\gemini.js','lib\local-context.js','lib\processes.js',
    'lib\prompt.js','lib\reply-images.js','lib\sessions.js','lib\usage.js')
foreach ($name in $serverFiles) {
    Copy-Item -LiteralPath (Join-Path "$root\HomeServer" $name) -Destination (Join-Path $server $name)
    if ($name.EndsWith('.js')) {
        node --check (Join-Path $server $name)
        if ($LASTEXITCODE) { throw "Syntax error in $name" }
    }
}
foreach ($name in @('DevRelay-Installer.iss','config.example.json','Test-ClientInstallAcl.ps1','Manage-AllowedUsers.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $stage
}
Copy-Item -LiteralPath "$root\README.md" -Destination "$stage\PUBLIC_SETUP.md"

$secrets = @(
    if ($AuditPrivateRoot) {
        $auditEnv = Join-Path $AuditPrivateRoot 'HomeServer\.env'
        $external = $env:DEVRELAY_SECRETS_FILE
        $local = Get-Content -LiteralPath $auditEnv
        if (!$external) {
            foreach ($line in $local) {
                if ($line -match '^\s*DEVRELAY_SECRETS_FILE\s*=\s*(.+)$') { $external = $Matches[1].Trim().Trim('"', "'"); break }
            }
        }
        $lines = @($local)
        if ($external) { $lines += Get-Content -LiteralPath $external }
        foreach ($line in $lines) {
            if ($line -match '^\s*\w*(?:KEY|TOKEN|PASSWORD|SECRET)\s*=\s*(.+)$') { $Matches[1].Trim().Trim('"', "'") }
        }
        foreach ($name in @('RELAY_KEY','OPENAI_API_KEY','GROQ_API_KEY','GEMINI_API_KEY','GOOGLE_API_KEY','ANTHROPIC_API_KEY')) {
            [Environment]::GetEnvironmentVariable($name)
        }
    }
) | Where-Object { $_ -and $_.Length -ge 12 } | Sort-Object -Unique
if ($AuditPrivateRoot -and !$secrets) { throw 'No credential values resolved for the requested exact-match audit.' }
$signature = 'AIza[0-9A-Za-z_-]{35}|gsk_[0-9A-Za-z]{30,}|sk-[0-9A-Za-z_-]{20,}|gh[pousr]_[0-9A-Za-z_]{20,}|github_pat_[0-9A-Za-z_]{20,}|-----BEGIN ([A-Z]+ )?PRIVATE KEY-----'
$privatePath = '(?i)[A-Z]:[\\/](?:Users[\\/]|ClaudeCode[\\/])[^\x00\r\n]{1,240}\.pdb(?:\x00|$)|X:[\\/]+Jiny[\\/]|\\\\kacenka[\\/]'
$sources = @(git -C $root ls-files | ForEach-Object { Get-Item -LiteralPath (Join-Path $root $_) })
if ($LASTEXITCODE -or !$sources) { throw 'Stage the reviewed public source files in Git before building.' }
foreach ($file in $sources + @(Get-ChildItem -LiteralPath $stage -File -Recurse -Force)) {
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    foreach ($encoding in @([Text.Encoding]::UTF8, [Text.Encoding]::Unicode)) {
        $body = $encoding.GetString($bytes)
        if ($file.Name -ne 'Build.ps1' -and ($body -cmatch $signature -or $body -match $privatePath)) {
            throw "Possible secret or private path in $($file.Name)"
        }
        foreach ($value in $secrets) {
            if ($body.Contains($value, [StringComparison]::Ordinal)) { throw "Local secret found in $($file.Name)" }
        }
    }
}

function Sign-ReleaseFile([string]$File) {
    & $SignTool sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $File
    if ($LASTEXITCODE -or (Get-AuthenticodeSignature -FilePath $File).Status -ne 'Valid') {
        throw "Signature verification failed for $(Split-Path $File -Leaf)."
    }
}
if ($signing) { Sign-ReleaseFile "$client\DesktopHookService.exe" }
else { Write-Warning 'Unsigned local test build. Do not publish this installer.' }
& $Compiler "/O$output" "$stage\DevRelay-Installer.iss"
if ($LASTEXITCODE) { throw 'Inno Setup compilation failed.' }
$installer = Join-Path $output 'Setup.exe'
if ($signing) { Sign-ReleaseFile $installer }
$hash = Get-FileHash -LiteralPath $installer -Algorithm SHA256
[IO.File]::WriteAllText("$installer.sha256", "$($hash.Hash.ToLowerInvariant())  Setup.exe`n")
Write-Output "Staged source and payload passed the release scan: $stage"
