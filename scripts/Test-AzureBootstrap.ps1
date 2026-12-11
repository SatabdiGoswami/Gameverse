$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$fixture = Join-Path ([IO.Path]::GetTempPath()) ("gameverse-bootstrap-test-{0}" -f [guid]::NewGuid())
$files = @('scripts\Initialize-AzureCluster.ps1', 'deploy\argocd\application.yaml')
$global:GameVerseBootstrapTestSecrets = New-Object Collections.Generic.List[object]
$global:GameVerseBootstrapTestCalls = New-Object Collections.Generic.List[object]
$originalToken = $env:ARGOCD_REPOSITORY_TOKEN
$originalKubeconfig = $env:KUBECONFIG
$originalExitCode = $global:LASTEXITCODE
$global:GameVerseBootstrapTestFailHelm = $false

function az {
    $global:LASTEXITCODE = 0
    $global:GameVerseBootstrapTestCalls.Add(@('az') + $args)
    if ($args[0] -eq 'deployment') {
        '{"aksName":{"value":"test-aks"},"keyVaultName":{"value":"test-vault"}}'
    } elseif ($args[0] -eq 'keyvault') {
        'test-only-vault-value'
    }
}
function kubelogin { $global:LASTEXITCODE = 0 }
function helm {
    $global:LASTEXITCODE = 0
    if ($global:GameVerseBootstrapTestFailHelm) { $global:LASTEXITCODE = 7 }
}
function kubectl {
    $global:LASTEXITCODE = 0
    $global:GameVerseBootstrapTestCalls.Add(@('kubectl') + $args)
    if ($args -contains '--server-side') {
        $global:GameVerseBootstrapTestSecrets.Add(($input | Out-String | ConvertFrom-Json))
    }
    if ($args -contains 'jsonpath={.status.loadBalancer.ingress[0].ip}') { '203.0.113.2' }
}

try {
    foreach ($file in $files) {
        $target = Join-Path $fixture $file
        New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
        Copy-Item (Join-Path $root $file) $target
    }
    $path = Join-Path $fixture 'deploy\argocd\application.yaml'
    $text = [regex]::Replace([IO.File]::ReadAllText($path), 'repoURL: \S+', 'repoURL: https://github.com/test-owner/gameverse.git')
    [IO.File]::WriteAllText($path, $text.Replace('path: deploy/k8s', 'path: deploy/azure'))
    $bootstrap = Join-Path $fixture 'scripts\Initialize-AzureCluster.ps1'
    $parameters = @{ SubscriptionId = '00000000-0000-0000-0000-000000000001'; ResourceGroup = 'rg-test'; Apply = $true }
    $env:ARGOCD_REPOSITORY_TOKEN = $null
    $env:KUBECONFIG = 'original-test-context'
    $rejected = $false
    try { & $bootstrap @parameters } catch {
        if ($_.Exception.Message -notlike 'Set ARGOCD_REPOSITORY_TOKEN*') { throw }
        $rejected = $true
    }
    if (-not $rejected -or $global:GameVerseBootstrapTestCalls.Count) { throw 'Private repositories without credentials must fail before cloud operations.' }
    $env:ARGOCD_REPOSITORY_TOKEN = 'test-only-repository-token'
    & $bootstrap @parameters -PublicRepository
    $repo = $global:GameVerseBootstrapTestSecrets[1]
    if ($repo.data.PSObject.Properties.Name -contains 'password' -or
        $repo.data.PSObject.Properties.Name -contains 'username') {
        throw 'Public repository access must not transmit a token, even when one is present in the environment.'
    }
    $global:GameVerseBootstrapTestSecrets.Clear()
    & $bootstrap @parameters
    $repo = $global:GameVerseBootstrapTestSecrets[1]
    $password = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($repo.data.password))
    if ($password -ne 'test-only-repository-token' -or $repo.metadata.labels.'argocd.argoproj.io/secret-type' -ne 'repository') {
        throw 'Private repository credentials must be synchronized through the Argo repository Secret.'
    }
    foreach ($call in $global:GameVerseBootstrapTestCalls) {
        if ($call -contains 'test-only-repository-token' -or $call -contains 'test-only-vault-value') {
            throw 'Secret values must not appear in native command arguments.'
        }
    }
    $global:GameVerseBootstrapTestFailHelm = $true
    $rejected = $false
    try { & $bootstrap @parameters -PublicRepository } catch {
        if ($_.Exception.Message -notlike 'helm failed.*') { throw }
        $rejected = $true
    }
    if (-not $rejected -or $env:KUBECONFIG -ne 'original-test-context') {
        throw 'Bootstrap failures must propagate and restore the previous Kubernetes context.'
    }
    Write-Host 'PASS: public GitHub without credentials, private GitHub token handling, native failure propagation and context restoration.'
} finally {
    $env:ARGOCD_REPOSITORY_TOKEN = $originalToken
    $env:KUBECONFIG = $originalKubeconfig
    $global:LASTEXITCODE = $originalExitCode
    Remove-Variable GameVerseBootstrapTestSecrets, GameVerseBootstrapTestCalls, GameVerseBootstrapTestFailHelm -Scope Global
    foreach ($file in $files) {
        $target = Join-Path $fixture $file
        if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Force }
    }
    foreach ($directory in @('scripts', 'deploy\argocd', 'deploy', '')) {
        $target = Join-Path $fixture $directory
        if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target }
    }
}
