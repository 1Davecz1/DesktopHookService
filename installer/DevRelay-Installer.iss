[Setup]
AppId=DesktopHookService.Public
AppName=DesktopHookService
AppVersion=2.0.0
DefaultDirName=C:\ClaudeCode\DevRelay
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputBaseFilename=Setup
Compression=lzma2
SolidCompression=yes

[Types]
Name: full; Description: "Full setup"
Name: server; Description: "Server only"
Name: client; Description: "Client only"

[Components]
Name: server; Description: "HomeServer"; Types: full server
Name: client; Description: "Desktop client"; Types: full client

[Files]
Source: "Test-ClientInstallAcl.ps1"; Flags: dontcopy
Source: "Manage-AllowedUsers.ps1"; DestDir: "X:\DesktopHookService\DesktopHookService\bin"; Components: client; Flags: ignoreversion
Source: "Manage-AllowedUsers.ps1"; DestDir: "{app}\HomeServer"; Components: server; Flags: ignoreversion
Source: "client\*"; DestDir: "X:\DesktopHookService\DesktopHookService\bin"; Components: client; Flags: ignoreversion
Source: "server\*"; DestDir: "{app}\HomeServer"; Components: server; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "config.example.json"; DestDir: "{app}\HomeServer"; DestName: "config.json"; Components: server; Flags: onlyifdoesntexist uninsneveruninstall
Source: "PUBLIC_SETUP.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\DesktopHookService\Desktop client"; Filename: "X:\DesktopHookService\DesktopHookService\bin\DesktopHookService.exe"; Components: client
Name: "{userprograms}\DesktopHookService\HomeServer"; Filename: "{app}\HomeServer\start.bat"; WorkingDir: "{app}\HomeServer"; Components: server
Name: "{userprograms}\DesktopHookService\Setup guide"; Filename: "{app}\PUBLIC_SETUP.md"
Name: "{userprograms}\DesktopHookService\Manage allowed users"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -File ""X:\DesktopHookService\DesktopHookService\bin\Manage-AllowedUsers.ps1"""; Components: client
Name: "{userprograms}\DesktopHookService\Manage allowed users (server)"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -File ""{app}\HomeServer\Manage-AllowedUsers.ps1"""; Components: server

[Code]
var
  QueuePage: TInputDirWizardPage;
  UsersPage: TWizardPage;
  Accounts: TNewListBox;
  AccountInput: TNewEdit;

const
  PolicyFile = 'X:\DesktopHookService\DesktopHookService\bin\allowed_users.json';

function QualifiedAccount(const Name: String): Boolean;
var
  Position, I: Integer;
begin
  Result := False;
  Position := Pos('\', Name);
  if (Length(Name) > 256) or (Position < 2) or (Position = Length(Name)) or
    (Pos('\', Copy(Name, Position + 1, Length(Name))) > 0) then exit;
  for I := 1 to Length(Name) do
    if (Ord(Name[I]) < 32) or (Name[I] = '"') or (Name[I] = '/') then exit;
  Result := True;
end;

procedure AddAccount(const Name: String);
begin
  if not QualifiedAccount(Name) then
    MsgBox('Enter a Windows account as COMPUTER\username or DOMAIN\username.', mbError, MB_OK)
  else if Accounts.Items.IndexOf(Name) < 0 then
    Accounts.Items.Add(Name);
end;

procedure AddCurrent(Sender: TObject);
begin
  AddAccount(GetEnv('USERDOMAIN') + '\' + GetUserNameString);
end;

procedure AddEntered(Sender: TObject);
begin
  AddAccount(Trim(AccountInput.Text));
  AccountInput.Text := '';
end;

procedure RemoveSelected(Sender: TObject);
begin
  if Accounts.ItemIndex >= 0 then Accounts.Items.Delete(Accounts.ItemIndex);
end;

procedure AccountButton(const Caption: String; Left, Top, Width: Integer; Handler: TNotifyEvent);
var
  Button: TNewButton;
begin
  Button := TNewButton.Create(UsersPage.Surface);
  Button.Parent := UsersPage.Surface;
  Button.SetBounds(ScaleX(Left), ScaleY(Top), ScaleX(Width), ScaleY(24));
  Button.Caption := Caption;
  Button.OnClick := Handler;
end;

procedure InitializeWizard;
begin
  QueuePage := CreateInputDirPage(wpSelectComponents, 'Shared queue', 'Choose the data folder',
    'Use the same shared folder on both PCs. Existing settings are preserved.', False, '');
  QueuePage.Add('Data folder:');
  QueuePage.Values[0] := 'X:\Data';
  UsersPage := CreateCustomPage(QueuePage.ID, 'Allowed Windows users',
    'Choose who may open the desktop app. You can change this list after setup.');
  Accounts := TNewListBox.Create(UsersPage.Surface);
  Accounts.Parent := UsersPage.Surface;
  Accounts.SetBounds(0, 0, UsersPage.SurfaceWidth, ScaleY(94));
  AccountInput := TNewEdit.Create(UsersPage.Surface);
  AccountInput.Parent := UsersPage.Surface;
  AccountInput.SetBounds(0, ScaleY(104), UsersPage.SurfaceWidth, ScaleY(24));
  AccountButton('Add my Windows account', 0, 137, 155, @AddCurrent);
  AccountButton('Add another user', 161, 137, 112, @AddEntered);
  AccountButton('Remove', 279, 137, 76, @RemoveSelected);
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = UsersPage.ID) and
    (not WizardIsComponentSelected('client') or not WizardIsComponentSelected('server') or FileExists(PolicyFile));
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Folder: String;
begin
  Result := True;
  if (CurPageID = UsersPage.ID) and (Accounts.Items.Count = 0) then
  begin
    MsgBox('Add at least one Windows account to continue.', mbError, MB_OK);
    Result := False;
    exit;
  end;
  if CurPageID <> QueuePage.ID then exit;
  Folder := Trim(QueuePage.Values[0]);
  if (Length(Folder) < 3) or (Pos('"', Folder) > 0) or (Pos(#13, Folder) > 0) or
    (Pos(#10, Folder) > 0) or ((Copy(Folder, 1, 2) <> '\\') and (Copy(Folder, 2, 2) <> ':\')) then
  begin
    MsgBox('Enter an absolute drive or UNC path.', mbError, MB_OK);
    Result := False;
    exit;
  end;
  if WizardIsComponentSelected('client') and not DirExists('X:\') then
  begin
    MsgBox('Connect drive X: under your current Windows account, then retry.', mbError, MB_OK);
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
  Args, Folder: String;
begin
  Result := '';
  Folder := Trim(QueuePage.Values[0]);
  if (Length(Folder) < 3) or (Pos('"', Folder) > 0) or (Pos(#13, Folder) > 0) or
    (Pos(#10, Folder) > 0) or ((Copy(Folder, 1, 2) <> '\\') and (Copy(Folder, 2, 2) <> ':\')) then
  begin
    Result := 'Enter an absolute queue path.';
    exit;
  end;
  if WizardIsComponentSelected('client') and WizardIsComponentSelected('server') and
    not FileExists(PolicyFile) and (Accounts.Items.Count = 0) then
  begin
    Result := 'Add at least one Windows account using interactive Setup.';
    exit;
  end;
  ExtractTemporaryFile('Test-ClientInstallAcl.ps1');
  Args := '-NoLogo -NoProfile -NonInteractive -File "' + ExpandConstant('{tmp}\Test-ClientInstallAcl.ps1') +
    '" -QueuePath "' + AddBackslash(Folder) + '."';
  if WizardIsComponentSelected('server') then
    Args := Args + ' -CheckServer -ServerPath "' + ExpandConstant('{app}\HomeServer') + '"';
  if WizardIsComponentSelected('client') then Args := Args + ' -CheckClient';
  if WizardIsComponentSelected('client') and not WizardIsComponentSelected('server') then
    Args := Args + ' -RequirePolicy';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    Args, '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
  begin
    Result := 'Windows could not run the prerequisite checks.';
    exit;
  end;
  case ExitCode of
    2: Result := 'Install a supported Node.js LTS version on the server and reopen Setup.';
    3: Result := 'Install the .NET 8 Desktop Runtime (Windows x64) and retry.';
    4: Result := 'Ask the installation owner to create the allowed-users list before installing the client.';
    5: Result := 'The queue cannot be reached or written. Check the mapped drive and share permissions.';
    6: Result := 'HomeServer cannot be installed in its folder on C:. Ask the installation owner to prepare a writable folder.';
    0: Result := '';
    else Result := 'Prepare the protected X: client folder, then retry. See the setup guide for permissions.';
  end;
end;

function SaveUtf8(const FileName, Contents: string): Boolean;
var
  Lines: TArrayOfString;
begin
  SetArrayLength(Lines, 1);
  Lines[0] := Contents;
  Result := SaveStringsToUTF8File(FileName, Lines, False);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Queue, Target, JsonPath, Policy, Name: String;
  I: Integer;
begin
  if CurStep <> ssPostInstall then exit;
  Queue := Trim(QueuePage.Values[0]);
  if not ForceDirectories(AddBackslash(Queue) + 'in') or
     not ForceDirectories(AddBackslash(Queue) + 'out') then
    RaiseException('Could not create the shared queue folders.');
  if WizardIsComponentSelected('server') then
  begin
    Target := ExpandConstant('{app}\HomeServer\.env');
    if not FileExists(Target) then
      if not SaveUtf8(Target, 'DATA_DIR=' + Queue) then
        RaiseException('Could not create the HomeServer configuration.');
  end;
  if WizardIsComponentSelected('client') then
  begin
    Target := 'X:\DesktopHookService\DesktopHookService\bin\settings.json';
    if not FileExists(Target) then
    begin
      JsonPath := Queue;
      StringChangeEx(JsonPath, '\', '\\', True);
      if not SaveUtf8(Target, '{"DataDir":"' + JsonPath + '"}') then
        RaiseException('Could not create the client configuration.');
    end;
    if not FileExists(PolicyFile) and WizardIsComponentSelected('server') then
    begin
      Policy := '[';
      for I := 0 to Accounts.Items.Count - 1 do
      begin
        if I > 0 then Policy := Policy + ',';
        Name := Accounts.Items[I];
        StringChangeEx(Name, '\', '\\', True);
        Policy := Policy + '"' + Name + '"';
      end;
      if not SaveUtf8(PolicyFile + '.setup-new', Policy + ']') or
         not RenameFile(PolicyFile + '.setup-new', PolicyFile) then
        RaiseException('Could not save the allowed-users list.');
    end;
  end;
end;
