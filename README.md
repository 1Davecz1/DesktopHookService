# DesktopHookService

DesktopHookService is a Windows desktop client and HomeServer for AI providers. The client sends encrypted jobs using a shared folder.

## Install

1. Install the .NET 8 Desktop Runtime (Windows x64) on the client and a supported Node.js LTS release (22 or later) on the server.
2. Prepare a protected `X:\DesktopHookService\DesktopHookService\bin` on a mapped drive or local volume. Its owner must be the installer account, Administrators, or SYSTEM. Give other users read and execute access only. Keep the queue separate and restrict it to trusted accounts.
3. Run Setup. Choose **Full setup**, **Server only**, or **Client only** and enter the shared queue path. In Full setup, add at least one Windows account to the empty **Allowed Windows users** list.
4. On the server, generate a fresh 32-byte random key in Base64 and set it as `RELAY_KEY` in HomeServer's `.env`. Add one provider key there, or install and authenticate a supported CLI under the HomeServer account.
5. On each allowed client account, securely add the same relay key to `%LOCALAPPDATA%\DesktopHookService\appsettings.json` as `{"RelayKey":"your-new-key"}`. Keep all credentials outside the share.
6. Launch HomeServer from Start, then open DesktopHookService, select the configured provider, and send a test prompt. Stop HomeServer with Ctrl+C in its console.

### Two PCs and account changes

Install Server only on the server. Have the installation owner open **Manage allowed users (server)** with the protected client drive mapped as `X:`, create the list, and add each client account as `COMPUTER\username` or `DOMAIN\username`. The user can run `whoami` to see the account name. Then install Client only. Both computers must use paths to the same queue.

Use **Manage allowed users** after installation to add or remove accounts. Changes apply on the next client launch. Windows permissions control who can edit the list. The launcher list does not grant filesystem access or permission to send jobs. The server requires the relay key, and the share should be restricted to trusted users with that key.

The public client stores encrypted saved chats under the user's local app data. Upgrades preserve existing settings, chats, and the allowed-users list. The public build never imports chats from another installation's shared drive.

## Build the installer

From PowerShell 7 with the .NET SDK, Node.js and Inno Setup installed, run:

```powershell
./installer/Build.ps1 -Compiler 'C:\Path\To\ISCC.exe'
```

By default the build writes a local test installer and SHA-256 checksum under `artifacts`. Publisher signing requires SignTool, a valid code-signing certificate with its private key, and a timestamp service. The build supports those inputs via `-SignTool`, `-CertificateThumbprint`, and `-TimestampUrl`.
