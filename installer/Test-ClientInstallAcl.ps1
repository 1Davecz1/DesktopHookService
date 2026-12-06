param([switch]$CheckServer, [switch]$CheckClient,
    [Parameter(Mandatory)][string]$QueuePath, [string]$ServerPath, [string]$ClientPath)

$ErrorActionPreference = 'Stop'
$directory = $ClientPath
$current = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$trusted = @($current, 'S-1-5-18', 'S-1-5-32-544',
    'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464') # Windows TrustedInstaller
$writeMask = 2 -bor 4 -bor 16 -bor 64 -bor 256 -bor 65536 -bor 262144 -bor 524288
$ancestorMask = 64 -bor 65536 -bor 262144 -bor 524288

function Assert-Protected([string]$Path, [int]$Mask) {
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Reparse point.' }
    $sections = [Security.AccessControl.AccessControlSections]::Owner -bor [Security.AccessControl.AccessControlSections]::Access
    $acl = if ($item.PSIsContainer) {
        [IO.Directory]::GetAccessControl($Path, $sections)
    } else {
        [IO.File]::GetAccessControl($Path, $sections)
    }
    if ($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin $trusted) { throw 'Unexpected owner.' }
    foreach ($rule in $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq 'Allow' -and
            !($rule.PropagationFlags -band [Security.AccessControl.PropagationFlags]::InheritOnly) -and
            ($rule.FileSystemRights -band $Mask) -and $rule.IdentityReference.Value -notin $trusted) {
            throw 'Unexpected writable access.'
        }
    }
}

function Assert-Writable([string]$Path) {
    $probe = Join-Path $Path ('.setup-probe-' + [guid]::NewGuid().ToString('N'))
    $stream = [IO.File]::Open($probe, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try { $stream.WriteByte(0) }
    finally { $stream.Dispose(); [IO.File]::Delete($probe) }
}

if ($CheckServer) {
    try {
        $node = Get-Command node.exe -CommandType Application | Select-Object -First 1
        $version = [string](& $node.Source --version)
        if ($LASTEXITCODE -ne 0 -or $version -notmatch '^v(\d+)\.' -or [int]$Matches[1] -lt 22) { exit 2 }
    } catch { exit 2 }
    try {
        [void][IO.Directory]::CreateDirectory($ServerPath)
        Assert-Writable $ServerPath
    } catch { exit 6 }
}
if ($CheckClient) {
$dotnetRoot = Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.WindowsDesktop.App'
if (!(Get-ChildItem -LiteralPath $dotnetRoot -Directory -ErrorAction SilentlyContinue | Where-Object Name -Match '^8\.0\.\d+$')) { exit 3 }

try {
    [void][IO.Directory]::CreateDirectory($directory)
    Assert-Protected $directory $writeMask
    for ($parent = (Get-Item -LiteralPath $directory).Parent; $parent; $parent = $parent.Parent) {
        Assert-Protected $parent.FullName $ancestorMask
    }
    foreach ($file in Get-ChildItem -LiteralPath $directory -File -Force) {
        Assert-Protected $file.FullName $writeMask
    }
    Assert-Writable $directory
    $policy = Join-Path $directory 'allowed_users.json'
    if (Test-Path -LiteralPath $policy) {
        try {
            $item = Get-Item -LiteralPath $policy
            if ($item.Length -lt 4 -or $item.Length -gt 65536) { exit 4 }
            $raw = Get-Content -LiteralPath $policy -Raw -Encoding UTF8
            if ($raw.TrimStart()[0] -ne '[') { exit 4 }
            $accounts = @($raw | ConvertFrom-Json)
            if (!$accounts.Count -or @($accounts | Where-Object { $_ -isnot [string] -or $_ -notmatch '^[^\\/\x00-\x1f]+\\[^\\/\x00-\x1f]+$' -or $_ -ne $_.Trim() -or $_.Length -gt 256 }).Count) { exit 4 }
        } catch { exit 4 }
    }
} catch {
    Write-Output "Client folder check failed: $($_.Exception.Message)"
    exit 7
}
}

try {
    foreach ($subdirectory in @('in','out')) {
        $queue = Join-Path $QueuePath $subdirectory
        [void][IO.Directory]::CreateDirectory($queue)
        if ($subdirectory -eq 'out' -and !$CheckServer) { continue }
        Assert-Writable $queue
    }
} catch { exit 5 }
exit 0
