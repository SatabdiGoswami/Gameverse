[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$SubscriptionId,
    [Parameter(Mandatory)][string]$ResourceGroup,
    [switch]$PublicRepository,
    [switch]$Apply
)
$ErrorActionPreference = 'Stop'
if (-not $Apply) { throw 'This installs controllers and secrets on AKS. Review the deployment guide, then explicitly pass -Apply.' }
foreach ($tool in @('az', 'kubectl', 'kubelogin', 'helm')) {
    Get-Command $tool -ErrorAction Stop | Out-Null
}
$root = Split-Path $PSScriptRoot -Parent
$application = [IO.File]::ReadAllText((Join-Path $root 'deploy\argocd\application.yaml'))
if ($application.Contains('REPLACE_') -or -not $application.Contains('path: deploy/azure')) {
    throw 'Run Set-AzureConfiguration.ps1 and commit the configuration first.'
}
$repoMatch = [regex]::Match($application, '(?m)^\s+repoURL: (https://(?:github\.com/[A-Za-z0-9-]+/[A-Za-z0-9._-]+|dev\.azure\.com/[A-Za-z0-9%._-]+/[A-Za-z0-9%._-]+/_git/[A-Za-z0-9%._-]+))\s*$')
if (-not $repoMatch.Success) { throw 'Expected a GitHub or Azure Repos HTTPS repoURL in the Argo CD application.' }
$repositoryValues = @{ type = 'git'; url = $repoMatch.Groups[1].Value.Trim() }
if (-not $PublicRepository) {
    $repositoryToken = $env:ARGOCD_REPOSITORY_TOKEN
    if ([string]::IsNullOrWhiteSpace($repositoryToken) -and $repositoryValues.url.StartsWith('https://dev.azure.com/')) {
        $repositoryToken = $env:AZURE_DEVOPS_READ_PAT
    }
    if ([string]::IsNullOrWhiteSpace($repositoryToken)) {
        throw 'Set ARGOCD_REPOSITORY_TOKEN to a repository-scoped read token, or pass -PublicRepository for a public repository.'
    }
    $repositoryValues.username = 'x-access-token'
    $repositoryValues.password = $repositoryToken
}
function Invoke-Checked {
    param([string]$Tool, [string[]]$Arguments)
    & $Tool @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Tool failed. Resolve the preceding error and rerun bootstrap." }
}
function Set-ClusterSecret {
    param([string]$Namespace, [string]$Name, [hashtable]$Values, [hashtable]$Labels = @{})
    $data = @{}
    foreach ($entry in $Values.GetEnumerator()) {
        $data[$entry.Key] = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($entry.Value))
    }
    @{
        apiVersion = 'v1'; kind = 'Secret'; type = 'Opaque'
        metadata = @{ namespace = $Namespace; name = $Name; labels = $Labels }
        data = $data
    } | ConvertTo-Json -Depth 6 -Compress | & kubectl apply --server-side --field-manager=gameverse-bootstrap -f -
    if ($LASTEXITCODE -ne 0) { throw "Could not synchronize secret $Namespace/$Name." }
}
$outputs = (Invoke-Checked az @(
    'deployment', 'group', 'show', '--subscription', $SubscriptionId.ToString(),
    '--resource-group', $ResourceGroup, '--name', 'gameverse-infra',
    '--query', 'properties.outputs', '--output', 'json', '--only-show-errors'
)) | ConvertFrom-Json
if (-not $outputs.aksName.value -or -not $outputs.keyVaultName.value) {
    throw 'Deployment outputs are missing. Complete infrastructure provisioning first.'
}
$previousKubeconfig = $env:KUBECONFIG
$kubeconfig = Join-Path ([IO.Path]::GetTempPath()) ("gameverse-{0}.kubeconfig" -f [guid]::NewGuid())
try {
    $env:KUBECONFIG = $kubeconfig
    Invoke-Checked az @(
        'aks', 'get-credentials', '--subscription', $SubscriptionId.ToString(),
        '--resource-group', $ResourceGroup, '--name', $outputs.aksName.value,
        '--file', $kubeconfig, '--only-show-errors'
    )
    Invoke-Checked kubelogin @('convert-kubeconfig', '-l', 'azurecli')
    Invoke-Checked kubectl @('get', 'nodes')
    Invoke-Checked kubectl @('apply', '-f', (Join-Path $root 'deploy\k8s\namespace.yaml'))
    $connection = Invoke-Checked az @(
        'keyvault', 'secret', 'show', '--vault-name', $outputs.keyVaultName.value,
        '--name', 'database-connection', '--query', 'value', '--output', 'tsv', '--only-show-errors'
    )
    $jwt = Invoke-Checked az @(
        'keyvault', 'secret', 'show', '--vault-name', $outputs.keyVaultName.value,
        '--name', 'jwt-key', '--query', 'value', '--output', 'tsv', '--only-show-errors'
    )
    if ([string]::IsNullOrWhiteSpace($connection) -or [string]::IsNullOrWhiteSpace($jwt)) {
        throw 'Key Vault returned empty application secrets.'
    }
    Set-ClusterSecret 'gameverse' 'gameverse-secrets' @{ 'database-connection' = $connection; 'jwt-key' = $jwt }
    Invoke-Checked helm @('repo', 'add', 'traefik', 'https://traefik.github.io/charts', '--force-update')
    Invoke-Checked helm @('repo', 'add', 'argo', 'https://argoproj.github.io/argo-helm', '--force-update')
    Invoke-Checked helm @('repo', 'update')
    Invoke-Checked helm @(
        'upgrade', '--install', 'traefik', 'traefik/traefik', '--version', '43.2.0',
        '--namespace', 'traefik', '--create-namespace', '--wait', '--timeout', '10m',
        '--values', (Join-Path $root 'deploy\azure\traefik-values.yaml')
    )
    Invoke-Checked helm @(
        'upgrade', '--install', 'cert-manager', 'oci://quay.io/jetstack/charts/cert-manager',
        '--version', 'v1.21.3', '--namespace', 'cert-manager', '--create-namespace',
        '--set', 'crds.enabled=true', '--wait', '--timeout', '10m'
    )
    Invoke-Checked helm @(
        'upgrade', '--install', 'argocd', 'argo/argo-cd', '--version', '10.20.9',
        '--namespace', 'argocd', '--create-namespace', '--wait', '--timeout', '10m',
        '--set', 'server.service.type=ClusterIP', '--set', 'server.ingress.enabled=false'
    )
    Set-ClusterSecret 'argocd' 'gameverse-repository' $repositoryValues @{ 'argocd.argoproj.io/secret-type' = 'repository' }
    $ip = ''
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        $ip = Invoke-Checked kubectl @(
            '-n', 'traefik', 'get', 'service', 'traefik',
            '-o', 'jsonpath={.status.loadBalancer.ingress[0].ip}'
        )
        if (-not [string]::IsNullOrWhiteSpace($ip)) { break }
        Start-Sleep -Seconds 10
    }
    if ([string]::IsNullOrWhiteSpace($ip)) { throw 'Load balancer IP was not allocated. Inspect the traefik Service events and Azure quota.' }
    Write-Host "Cluster bootstrap complete. Point your domain's DNS A record to $ip."
    Write-Host 'The application is NOT activated yet. Publish images, verify DNS, then follow the activation steps in DEPLOYMENT.md.'
} finally {
    $connection = $null
    $jwt = $null
    $repositoryToken = $null
    $repositoryValues.Clear()
    $env:KUBECONFIG = $previousKubeconfig
    if (Test-Path -LiteralPath $kubeconfig) { Remove-Item -LiteralPath $kubeconfig -Force }
}
