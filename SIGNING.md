# Signing a Windows release

For a public GitHub download, use an Authenticode signature on the executable. A signed Git commit covers a different part of the release process.

## One-time setup

1. Check [Microsoft’s current pricing and eligibility](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options). Individual Azure Artifact Signing accounts require a US or Canadian billing address and identity verification. The verified publisher name will be public.
2. Follow the [Azure setup guide](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart) to create an Artifact Signing account, validate your identity and create a **Public Trust** certificate profile. Give the identity doing the signing the **Artifact Signing Certificate Profile Signer** role on that profile.
3. Follow [Microsoft’s SignTool instructions](https://learn.microsoft.com/en-us/azure/artifact-signing/how-to-signing-integrations) to install the client tools, x64 Windows SDK SignTool and required runtime. Install the Azure CLI if you plan to use the login command below. Make sure the x64 signtool.exe is on your PATH.
4. Create a file called `metadata.json` in your Windows home directory. Replace the three values with your account’s regional endpoint, signing account name and profile name. Keep credentials out of this file and the repository.

```json
{
  "Endpoint": "https://eus.codesigning.azure.net/",
  "CodeSigningAccountName": "YOUR_ACCOUNT",
  "CertificateProfileName": "YOUR_PROFILE"
}
```

## Sign and package

Run the tests first. In PowerShell at the project root, set the DLL path to your installed x64 signing library. This signs a fresh build in `work` and leaves the running app and existing ZIP alone.

```powershell
$ErrorActionPreference = 'Stop'
$dlib = 'C:\PATH\TO\x64\Azure.CodeSigning.Dlib.dll'
$metadata = Join-Path $HOME 'metadata.json'
$exe = '.\work\signed\Proofsheet.exe'
$zip = '.\work\Proofsheet-signed.zip'
if (Test-Path -LiteralPath $zip) { throw 'Move the previous signed archive first.' }
Get-Item -LiteralPath $dlib, $metadata
Get-Command signtool.exe, az
az login
if ($LASTEXITCODE) { throw 'Azure login failed.' }
.\Build.ps1 -Output $exe
signtool.exe sign /fd SHA256 /tr http://timestamp.acs.microsoft.com /td SHA256 /dlib $dlib /dmdf $metadata $exe
if ($LASTEXITCODE) { throw 'Signing failed.' }
signtool.exe verify /pa /v /tw $exe
if ($LASTEXITCODE) { throw 'Signature or timestamp verification failed.' }
$signature = Get-AuthenticodeSignature -LiteralPath $exe
if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate) { throw 'Missing valid timestamped signature.' }
$signature.SignerCertificate.Subject
Compress-Archive -LiteralPath $exe, '.\dist\Quick start.txt', '.\dist\Amalfi Coast.pdf', '.\dist\Amalfi Coast.proofsheet' -DestinationPath $zip
```

Confirm the printed publisher matches your verified identity. Use `work\Proofsheet-signed.zip` for the release. Update the download link and unsigned-build notice in the README when you publish the signed file. Rebuilding the executable requires signing it again.

If you later move releases to GitHub Actions, [Microsoft’s signing action](https://github.com/Azure/artifact-signing-action) supports OpenID Connect. Restrict signing access to reviewed releases.
