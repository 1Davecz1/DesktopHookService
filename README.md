# DesktopHookService

DesktopHookService is a Windows desktop client and HomeServer for AI providers. The client sends encrypted jobs using a shared folder.

## Install

1. Install the .NET 8 Desktop Runtime (Windows x64) on the client and a supported Node.js LTS release (22 or later) on the server.
2. Run Setup. HomeServer defaults to `C:\ClaudeCode\DevRelay\HomeServer`. The client installs to `%LOCALAPPDATA%\DesktopHookClient`, normally on C:. The client folder must be protected against changes by other accounts.
3. Choose **Full setup**, **Server only**, or **Client only** and enter the queue path. Use `X:\Data` for a mapped share or a local directory for a single PC. On a fresh client install, add at least one Windows account to the empty **Allowed Windows users** list.
4. On the server, generate a fresh 32-byte random key in Base64 and set it as `RELAY_KEY` in HomeServer's `.env`. Add one provider key there, or install and authenticate a supported CLI under the HomeServer account.
5. On each allowed client account, securely add the same relay key to `%LOCALAPPDATA%\DesktopHookService\appsettings.json` as `{"RelayKey":"your-new-key"}`. Keep all credentials outside the share.
6. Launch HomeServer from Start, then open DesktopHookService, select the configured provider, and send a test prompt. Stop HomeServer with Ctrl+C in its console.

### Two PCs and account changes

Install **Server only** on the server and **Client only** on the client PC. Both computers must use paths to the same queue. Have the installation owner add the allowed client accounts as `COMPUTER\username` or `DOMAIN\username`. The user can run `whoami` to see the account name.

Use **Manage allowed users** after installation to add or remove accounts. Changes apply on the next client launch. Windows permissions control who can edit the list. The launcher list does not grant filesystem access or permission to send jobs. The server requires the relay key, and the share should be restricted to trusted users with that key.

### Launching the client from X:

Setup installs the client locally. To launch from X:, manually copy the entire `%LOCALAPPDATA%\DesktopHookClient` folder to `X:\DesktopHookClient`, then open `DesktopHookService.exe` there. Copy into a folder where only the installation owner or administrators can modify program files. Do not copy HomeServer, the server's environment file, or personal credentials to X:. For a second PC, check that the copied client's `settings.json` points to the queue as mapped on that PC and that the copied allowed-users list includes its intended Windows accounts. Update the copy when you upgrade or change its configuration.

The public client stores encrypted saved chats under the user's local app data. Upgrades preserve existing settings, chats, and the allowed-users list. The public build never imports chats from another installation's shared drive.

## Build the installer

From PowerShell 7 with the .NET SDK, Node.js and Inno Setup installed, run:

```powershell
./installer/Build.ps1 -Compiler 'C:\Path\To\ISCC.exe'
```

By default the build writes a local test installer and SHA-256 checksum under `artifacts`. Publisher signing requires SignTool, a valid code-signing certificate with its private key, and a timestamp service. The build supports those inputs via `-SignTool`, `-CertificateThumbprint`, and `-TimestampUrl`.
