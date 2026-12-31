# Signs the files it is given with the RevoScope certificate (Microsoft Artifact Signing), then checks each one.
# Only GitHub's build can do this: it needs the Azure sign-in in .github/workflows/build.yml. Needs PowerShell 7.
param([Parameter(Mandatory, ValueFromRemainingArguments)][string[]]$Files)
$ErrorActionPreference = 'Stop'
Import-Module ArtifactSigning -RequiredVersion 0.1.22
$params = @{
    Endpoint = 'https://cus.codesigning.azure.net/'; CodeSigningAccountName = 'RevoScopeSigning'; CertificateProfileName = 'RevoScope'
    Files = $Files -join ','; FileDigest = 'SHA256'; TimestampRfc3161 = 'http://timestamp.acs.microsoft.com'; TimestampDigest = 'SHA256'
}
# use only the sign-in the build made with the Azure CLI
foreach ($c in 'Environment', 'WorkloadIdentity', 'ManagedIdentity', 'SharedTokenCache', 'VisualStudio', 'VisualStudioCode', 'AzurePowerShell', 'AzureDeveloperCli', 'InteractiveBrowser') { $params["Exclude${c}Credential"] = $true }
Invoke-ArtifactSigning @params
foreach ($f in $Files) {
    $s = Get-AuthenticodeSignature $f
    if ($s.Status -ne 'Valid' -or $s.SignerCertificate.Subject -notmatch 'CN=Brett White' -or -not $s.TimeStamperCertificate) { throw "Not signed properly: $f ($($s.Status))" }
    "signed: $(Split-Path $f -Leaf)"
}
