Add-Type -AssemblyName System.Windows.Forms
$ErrorActionPreference = 'Stop'
$directory = 'X:\DesktopHookService\DesktopHookService\bin'
$file = Join-Path $directory 'allowed_users.json'

function Notify([string]$Message) {
    [void][Windows.Forms.MessageBox]::Show($Message, 'Manage allowed users')
}

$form = New-Object Windows.Forms.Form
$form.Text = 'Manage allowed users'
$form.Width = 560
$form.Height = 420
$form.StartPosition = 'CenterScreen'
$desc = New-Object Windows.Forms.Label
$desc.SetBounds(14, 14, 510, 34)
$desc.Text = 'Enter one Windows account per line (COMPUTER\username or DOMAIN\username).'
$form.Controls.Add($desc)
$list = New-Object Windows.Forms.TextBox
$list.SetBounds(14, 52, 510, 244)
$list.Multiline = $true
$list.ScrollBars = 'Vertical'
$list.Anchor = 'Top, Bottom, Left, Right'
$form.Controls.Add($list)
$original = $null
try {
    if (Test-Path -LiteralPath $file) {
        $item = Get-Item -LiteralPath $file
        if ($item.Length -gt 65536 -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Invalid policy file.'
        }
        $original = [IO.File]::ReadAllText($file)
        if ($original.TrimStart().StartsWith('[')) {
            $list.Lines = @($original | ConvertFrom-Json)
        }
    }
} catch { Notify 'The existing list could not be read. An installation administrator should repair it.'; exit 1 }

$current = New-Object Windows.Forms.Button
$current.SetBounds(14, 310, 170, 30)
$current.Anchor = 'Bottom, Left'
$current.Text = 'Add my Windows account'
$current.add_Click({
    $name = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    if ($name -notin $list.Lines) { $list.Lines = @($list.Lines | Where-Object { $_ }) + $name }
})
$form.Controls.Add($current)

$save = New-Object Windows.Forms.Button
$save.SetBounds(430, 310, 94, 30)
$save.Anchor = 'Bottom, Right'
$save.Text = 'Save'
$save.add_Click({
    $users = @($list.Lines | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Sort-Object -Unique)
    if (!$users.Count -or @($users | Where-Object { $_ -notmatch '^[^\\/"\x00-\x1f]+\\[^\\/"\x00-\x1f]+$' -or $_.Length -gt 256 }).Count) {
        Notify 'Add at least one valid Windows account.'
        return
    }
    $json = ConvertTo-Json -InputObject $users -Compress
    if ([Text.Encoding]::UTF8.GetByteCount($json) -gt 65536) { Notify 'The allowed-users list is too large.'; return }
    $temporary = Join-Path $directory ('.allowed-users-' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        if ($original -ne $null) {
            if (![IO.File]::Exists($file) -or [IO.File]::ReadAllText($file) -cne $original) {
                Notify 'The list has changed. Close this window and reopen it before editing.'
                return
            }
        }
        [IO.File]::WriteAllText($temporary, $json, [Text.UTF8Encoding]::new($false))
        if ($original -ne $null) { [IO.File]::Replace($temporary, $file, $null) }
        else { [IO.File]::Move($temporary, $file) }
        Notify 'Saved. The new list applies the next time the client opens.'
        $form.Close()
    } catch { Notify 'The list could not be saved. Check that the protected folder exists and your account has edit permissions.' }
    finally { if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) } }
})
$form.Controls.Add($save)
[void]$form.ShowDialog()
