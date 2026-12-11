[CmdletBinding()]
param([ValidateSet('GitHub', 'AzureRepos')][string]$Provider = 'GitHub')

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$fixture = Join-Path ([IO.Path]::GetTempPath()) ("gameverse-config-test-{0}" -f [guid]::NewGuid())
$files = @(
    'scripts\Set-AzureConfiguration.ps1'
    'deploy\azure\ingress.yaml'
    'deploy\azure\issuer.yaml'
    'deploy\argocd\application.yaml'
    'deploy\k8s\kustomization.yaml'
    'azure-pipelines.yml'
)
$settings = @{
    Hostname = 'game.example.test'
    CertificateEmail = 'operator@example.test'
    RepositoryUrl = 'https://github.com/test-owner/gameverse'
    AcrLoginServer = 'testgameverse.azurecr.io'
}
if ($Provider -eq 'AzureRepos') {
    $settings.RepositoryUrl = 'https://dev.azure.com/test-org/test-project/_git/gameverse'
}
try {
    foreach ($file in $files) {
        $target = Join-Path $fixture $file
        New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
        $text = [IO.File]::ReadAllText((Join-Path $root $file))
        # Restore initial placeholders so the regression also runs after configuring a real deployment.
        switch ($file) {
            'deploy\azure\ingress.yaml' {
                $text = [regex]::Replace($text, 'hosts: \["[^"]+"\]', 'hosts: ["REPLACE_PUBLIC_HOSTNAME"]')
                $text = [regex]::Replace($text, 'host: \S+', 'host: REPLACE_PUBLIC_HOSTNAME')
            }
            'deploy\azure\issuer.yaml' {
                $text = [regex]::Replace($text, 'email: \S+', 'email: REPLACE_CERTIFICATE_EMAIL')
            }
            'deploy\argocd\application.yaml' {
                $text = [regex]::Replace($text, 'repoURL: \S+', 'repoURL: https://github.com/REPLACE_OWNER/REPLACE_REPO.git')
                $text = $text.Replace('path: deploy/azure', 'path: deploy/k8s')
            }
            'deploy\k8s\kustomization.yaml' {
                $text = [regex]::Replace($text, 'newName: [^/]+/', 'newName: REPLACE_ACR.azurecr.io/')
            }
            'azure-pipelines.yml' {
                $text = [regex]::Replace($text, 'default: [a-z0-9]+\.azurecr\.io', 'default: REPLACE_ACR.azurecr.io')
            }
        }
        [IO.File]::WriteAllText($target, $text)
    }
    $script = Join-Path $fixture 'scripts\Set-AzureConfiguration.ps1'
    & $script @settings
    $pipeline = [IO.File]::ReadAllText((Join-Path $fixture 'azure-pipelines.yml'))
    if (-not $pipeline.Contains('default: testgameverse.azurecr.io') -or
        -not $pipeline.Contains('test "$ACR_SERVER" != "REPLACE_ACR.azurecr.io"')) {
        throw 'Configuration must set the registry default without rewriting the publication safety guard.'
    }
    $argo = [IO.File]::ReadAllText((Join-Path $fixture 'deploy\argocd\application.yaml'))
    if (-not $argo.Contains('path: deploy/azure') -or -not $argo.Contains($settings.RepositoryUrl)) {
        throw 'Argo CD must track the configured repository and HTTPS overlay.'
    }
    if ($Provider -eq 'GitHub' -and -not $argo.Contains("repoURL: $($settings.RepositoryUrl).git")) {
        throw 'GitHub URLs must be normalized to the .git URL required by Argo CD.'
    }
    $first = @($files | ForEach-Object { [IO.File]::ReadAllText((Join-Path $fixture $_)) })
    & $script @settings
    $second = @($files | ForEach-Object { [IO.File]::ReadAllText((Join-Path $fixture $_)) })
    if (Compare-Object $first $second) { throw 'Repeated configuration must be idempotent.' }
    $settings.Hostname = 'different.example.test'
    $rejected = $false
    try { & $script @settings } catch {
        if ($_.Exception.Message -notlike 'Existing configuration differs.*') { throw }
        $rejected = $true
    }
    if (-not $rejected) { throw 'Conflicting configuration must fail rather than silently succeeding.' }
    $afterRejection = @($files | ForEach-Object { [IO.File]::ReadAllText((Join-Path $fixture $_)) })
    if (Compare-Object $second $afterRejection) { throw 'Rejected configuration must not partially rewrite files.' }
    Write-Host "PASS ($Provider): configuration, publish guard, repeat configuration, conflict rejection without partial edits."
} finally {
    foreach ($file in $files) {
        $target = Join-Path $fixture $file
        if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Force }
    }
    foreach ($directory in @('scripts', 'deploy\azure', 'deploy\argocd', 'deploy\k8s', 'deploy', '')) {
        $target = Join-Path $fixture $directory
        if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target }
    }
}
