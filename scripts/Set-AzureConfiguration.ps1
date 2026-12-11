[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9](?:[a-z0-9.-]*[a-z0-9])?\.[a-z]{2,}$')][string]$Hostname,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$')][string]$CertificateEmail,
    [Parameter(Mandatory)][ValidatePattern('^https://(?:github\.com/[A-Za-z0-9-]+/[A-Za-z0-9._-]+|dev\.azure\.com/[A-Za-z0-9%._-]+/[A-Za-z0-9%._-]+/_git/[A-Za-z0-9%._-]+)$')][string]$RepositoryUrl,
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9]+\.azurecr\.io$')][string]$AcrLoginServer
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if ($RepositoryUrl.StartsWith('https://github.com/') -and -not $RepositoryUrl.EndsWith('.git')) {
    $RepositoryUrl += '.git'
}
$replacements = @{
    'REPLACE_PUBLIC_HOSTNAME' = $Hostname
    'REPLACE_CERTIFICATE_EMAIL' = $CertificateEmail
    'https://dev.azure.com/REPLACE_ORG/REPLACE_PROJECT/_git/REPLACE_REPO' = $RepositoryUrl
    'https://github.com/REPLACE_OWNER/REPLACE_REPO.git' = $RepositoryUrl
    'REPLACE_ACR.azurecr.io' = $AcrLoginServer
}
$files = @(
    'deploy\azure\ingress.yaml'
    'deploy\azure\issuer.yaml'
    'deploy\argocd\application.yaml'
    'deploy\k8s\kustomization.yaml'
    'azure-pipelines.yml'
)
$updates = foreach ($relative in $files) {
    $path = Join-Path $root $relative
    $text = [IO.File]::ReadAllText($path)
    foreach ($entry in $replacements.GetEnumerator()) {
        if ($relative -eq 'azure-pipelines.yml' -and $entry.Key -eq 'REPLACE_ACR.azurecr.io') {
            $text = $text.Replace('default: REPLACE_ACR.azurecr.io', "default: $AcrLoginServer")
        } else {
            $text = $text.Replace($entry.Key, $entry.Value)
        }
    }
    if ($relative -eq 'deploy\argocd\application.yaml') {
        $text = $text.Replace('path: deploy/k8s', 'path: deploy/azure')
    }
    [pscustomobject]@{ Path = $path; Content = $text }
}
if (-not ($updates[0].Content.Contains($Hostname) -and
    $updates[1].Content.Contains($CertificateEmail) -and
    $updates[2].Content.Contains($RepositoryUrl) -and
    $updates[3].Content.Contains($AcrLoginServer) -and
    $updates[4].Content.Contains($AcrLoginServer))) {
    throw 'Existing configuration differs. Edit the configured values explicitly; this helper replaces initial placeholders only.'
}
foreach ($update in $updates) {
    [IO.File]::WriteAllText($update.Path, $update.Content, (New-Object Text.UTF8Encoding $false))
}
Write-Host 'Azure configuration saved. Commit these non-secret changes before publishing images. Image publishing remains opt-in.'
