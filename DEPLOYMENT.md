# Deployment and operations

## Local presentation monitoring and recovery

The Compose `monitoring` profile now includes Loki and Alloy as well as
Prometheus and Grafana. The API writes bounded rolling structured logs to its
dedicated volume (seven files, at most 10 MB each); Alloy mounts only that log
volume read-only, not the Docker socket. Loki retains logs for seven days.
The root-only `log-init` job sets ownership of this dedicated volume for the
non-root API; it does not mount host directories.

In Grafana, open **Explore**, select **GameVerse logs**, and query:

```logql
{service_name="gameverse-api"} |= "PASTE_REQUEST_ID"
```

Use the request ID from an error banner or hint response. Do not project browser
storage, authorization headers, connection strings or the local `.env` file.
`scripts\Test-Assessment.ps1` verifies this path through Grafana, not just Loki.

Loki is unauthenticated and bound to loopback for this local demonstration only.
Do not expose its port publicly. Cloud log collection is not provisioned by this
change. Hint fault injection is enabled in local Compose only; it is off by
default in the API and should remain off for ordinary public play.

`scripts\Test-ImageRollback.ps1 -KnownGoodImage <verified-local-image>` replaces
only the API with the selected image, verifies retained completed-game data and
browser access, and returns to the candidate. It takes about a minute to complete
its fixture game before replacing containers. An image rollback is not a database
restore: it requires a compatible schema. There is no destructive schema migration
in this release. Database backup/restore must be planned and tested separately.

The frontend uses NGINX's container-local DNS resolver and a shared upstream zone,
so API container IP changes are picked up without restarting the frontend.
See [handover.md](handover.md) and [evidence-index.md](evidence-index.md).

## What is ready vs. what needs your environment

Ready for configuration: application Dockerfiles, persistent local Compose stack,
migrations, CI definition, Kubernetes workloads, Argo CD, monitoring, Azure Bicep
infrastructure, cluster bootstrap automation and a Traefik/cert-manager HTTPS overlay.

GitHub repository: https://github.com/SatabdiGoswami/Gameverse (public).

Still required: your Azure subscription, GitHub-to-Azure OIDC identity, public
domain/DNS access and approved cloud budget. The templates
create ACR, AKS, private PostgreSQL and Key Vault; the bootstrap installs controllers
and synchronizes secrets. No Azure resources have been provisioned by preparing these
files. Local validation is not evidence of a successful live deployment.

Push **this GameVerse folder as the repository root**. If keeping it in a larger
repository, prefix pipeline paths and Argo CD's source path accordingly.

## First Azure deployment (Central India, AKS + Argo CD)

Run all commands from the GameVerse repository root. This is a **demo-sized,
single-region deployment**, not a high-availability production platform.

### 1. Prerequisites and budget

- Install Azure CLI (2.61 or newer), Bicep (`az bicep install`), Helm 3.19 or newer,
  kubectl and kubelogin. Use a kubectl version within one minor version of your
  AKS server. Sign in with `az login` using your Entra user.
- Your deployment identity needs Contributor plus Role Based Access Control
  Administrator (or Owner) on the target resource group to create role assignments.
  Register `Microsoft.ContainerService`, `Microsoft.ContainerRegistry`,
  `Microsoft.Network`, `Microsoft.ManagedIdentity`, `Microsoft.DBforPostgreSQL`
  and `Microsoft.KeyVault` in the subscription if not already registered.
- Check Central India availability and quota for **at least three Standard_D2s_v5
  VMs** (two nodes plus upgrade surge), PostgreSQL Standard_B1ms and public IPs.
  Edit [main.bicepparam](deploy/azure/main.bicepparam) if another region/SKU is needed.
- Review costs in the Azure Pricing Calculator and create a subscription budget
  alert before provisioning. Two AKS nodes, disks, load balancer/public IPs,
  PostgreSQL, ACR, Key Vault and network traffic are chargeable. AKS's Free control
  plane tier does **not** make the deployment free. Budgets do not stop spending.
- Have a domain/subdomain you control, such as `game.your-domain.in`. No domain
  purchase or DNS changes are automated. Keep ports 80 and 443 reachable for
  certificate validation and application traffic.
- Push this folder to GitHub and wait for the **Build and test** Actions job to pass.
  Do not push `.env`, tokens, kubeconfigs, build outputs or secret parameter files.

The Azure overlay uses maintained Traefik rather than the old example's
ingress-nginx. Microsoft's security-patch support for the ingress-nginx application
routing add-on ended in November 2026. Do not install that retired controller.
The frontend's own NGINX web server is a different component.

### 2. Configure identity and secure parameters

```powershell
$subscription = '<your-subscription-id>'
$group = 'rg-gameverse-demo'
az account set --subscription $subscription
az group create --name $group --location centralindia --output none
$env:AZURE_OPERATOR_OBJECT_ID = az ad signed-in-user show --query id --output tsv
$env:AZURE_OPERATOR_CIDR = '<your-public-IPv4>/32'
```

Only this public IP/network can access the AKS API. Update it explicitly if your
office/VPN address changes. This does not restrict players' access to the game.

For a **first deployment only**, generate independent random secrets in memory:

```powershell
function New-CloudSecret {
    $bytes = New-Object byte[] 48
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    [Convert]::ToBase64String($bytes)
}
$env:GAMEVERSE_DATABASE_PASSWORD = New-CloudSecret
$env:GAMEVERSE_JWT_KEY = New-CloudSecret
```

Keep a secure password-manager copy until deployment succeeds. Never print secrets
into transcripts/screenshots, pass them on a command line, or commit them.
Bicep reads these environment variables as **secure** parameters. No secret is an
infrastructure output. Do not compile the parameter file to a persistent JSON file.

**For repeat infrastructure deployments, reuse existing values from Key Vault or
your password manager; do not rerun secret generation.** Changing the password
requires resynchronizing the Kubernetes Secret and restarting the API; changing
the JWT key invalidates existing sessions. Do not rotate during active games.

### 3. Validate, preview, then provision explicitly

```powershell
.\scripts\Deploy-AzureInfrastructure.ps1 -SubscriptionId $subscription -ResourceGroup $group
.\scripts\Deploy-AzureInfrastructure.ps1 -SubscriptionId $subscription -ResourceGroup $group -Mode WhatIf
# Only after checking quota, permissions and cost:
.\scripts\Deploy-AzureInfrastructure.ps1 -SubscriptionId $subscription -ResourceGroup $group -Mode Create
```

Default mode only validates. `WhatIf` shows resource IDs/change types, not secret
values. `Create` provisions paid resources; it does not publish or run the game.
Native command failures stop the scripts. Resolve failures before proceeding;
role assignments can take several minutes to propagate.

Infrastructure provides:

- Entra-authenticated AKS, disabled local admin accounts, restricted API access,
  managed control-plane/kubelet identities and scoped ACR pull permission.
- Two system nodes, Azure CNI overlay and automatic patch/node-image upgrades.
- PostgreSQL 17 with private VNet/DNS access only, seven-day backups and TLS
  certificate verification in the connection string.
- ACR with admin passwords disabled and Key Vault with RBAC, soft delete and
  purge protection. ACR and Key Vault have public service endpoints protected by
  identity/RBAC; this is not a fully private-endpoint deployment.
- No automatic seeding, no default application account and no embedded passwords.

Read **non-secret** output names:

```powershell
$outputs = az deployment group show --resource-group $group --name gameverse-infra --query properties.outputs --output json | ConvertFrom-Json
.\scripts\Set-AzureConfiguration.ps1 `
    -Hostname 'game.your-domain.in' `
    -CertificateEmail 'you@your-domain.in' `
    -RepositoryUrl 'https://github.com/SatabdiGoswami/Gameverse.git' `
    -AcrLoginServer $outputs.acrLoginServer.value
```

GitHub URLs without `.git` are normalized automatically. This helper fills the
initial placeholders and points Argo CD at `deploy/azure`. It is safe to repeat
with the same values; later configuration changes must be edited explicitly.
Review and commit the resulting non-secret configuration to `main`.

### 4. Configure GitHub Actions and publish the first images

The [GitHub Actions workflow](.github/workflows/azure.yml) validates pushes to `main`
and pull requests without Azure credentials. Publishing is a separate, manually
requested job that runs only on `main` after validation succeeds. Actions are pinned
to commit SHAs. Pull requests never receive the release identity or repository write
permission. No browser traces, credentials or test logs are uploaded as artifacts.

In GitHub **Settings > Environments**, create `azure-production`:

- Restrict deployment branches to **main**. Add a required reviewer if available
  and appropriate for your project.
- Add environment **secrets** `AZURE_CLIENT_ID`, `AZURE_TENANT_ID` and
  `AZURE_SUBSCRIPTION_ID` (the identity IDs, not a client password).
- Add environment **variable** `ACR_LOGIN_SERVER` with the exact ACR login server
  from the infrastructure outputs, matching the configured Kustomization.

In Azure, create a dedicated user-assigned managed identity for image publishing.
Give it **AcrPush only on this ACR**, not Contributor on the subscription.
Add a federated identity credential with these exact values:

| Setting | Value |
|---|---|
| Issuer | `https://token.actions.githubusercontent.com` |
| Subject | `repo:SatabdiGoswami/Gameverse:environment:azure-production` |
| Audience | `api://AzureADTokenExchange` |

Use that managed identity's client ID and tenant ID for the GitHub environment
secrets. No Azure client secret or ACR admin password is needed. Your Azure
administrator may need to create this identity/trust and role assignment.
See [Microsoft's OIDC setup guide](https://learn.microsoft.com/en-us/azure/developer/github/connect-from-azure-openid-connect).

The release job explicitly requests `contents: write` for its `GITHUB_TOKEN` and
`id-token: write` for OIDC. Ensure organization/repository policies permit these
permissions. The token updates only the GitOps image-tag file. The workflow
serializes releases, refuses stale source revisions, and never force-pushes or
rebases a release onto untested code. A concurrent change to `main` fails the push:
start a fresh release instead of forcing it.

**Branch rules:** this demo workflow commits the tag update directly to `main`.
If your rules require every change to arrive through a pull request, the push will
fail. Do not disable required protections as a workaround: adapt the tag update to
your approved PR process, or manually submit a PR with the published `gh-RUN_ID-
RUN_ATTEMPT` image tags and validate/approve it before merging. Keep application
review rules and the GitOps update policy consistent.

In **Actions > GameVerse CI and Azure release > Run workflow**, choose `main` and
check **publish_images**. Leave it unchecked for validation-only runs. Publishing
builds both Docker images, pushes unique `gh-RUN_ID-RUN_ATTEMPT` tags, then commits
the desired tags for Argo CD. Wait for both jobs to succeed, then pull the tag commit
into your local checkout. Do not run the alternative Azure DevOps publisher at the
same time.

### 5. Bootstrap controllers and secrets

For this **public GitHub repository**, Argo CD does not need a GitHub token:

```powershell
.\scripts\Initialize-AzureCluster.ps1 -SubscriptionId $subscription -ResourceGroup $group -PublicRepository -Apply
```

If you later make the repository private, create a short-lived, fine-grained GitHub
PAT limited to this repository with **Contents: Read-only**, then load it without
echoing it. Use a GitHub App with read-only repository access for a longer-lived
managed setup. The script supports the PAT path:

```powershell
$token = Read-Host 'Argo CD repository read token' -AsSecureString
$env:ARGOCD_REPOSITORY_TOKEN = [Net.NetworkCredential]::new('', $token).Password
try {
    .\scripts\Initialize-AzureCluster.ps1 -SubscriptionId $subscription -ResourceGroup $group -Apply
} finally {
    Remove-Item Env:\ARGOCD_REPOSITORY_TOKEN -ErrorAction SilentlyContinue
    $token = $null
}
```

This uses a temporary kubeconfig (removed afterward), creates the namespace and
application Secret from Key Vault **before** the PreSync migration, installs pinned
Traefik/cert-manager/Argo CD Helm charts, and registers the repository in the cluster.
For public repositories, no repository credential is stored or transmitted.
Private repository credentials and application secrets are piped to kubectl, not written to files
or passed as process arguments. Do not run with shell tracing/debug logging.
Argo CD remains internal (ClusterIP), not publicly exposed.

The bootstrap prints the ingress IP. Create the domain's DNS **A record** pointing
to it. Remove conflicting AAAA records if IPv6 is not configured. Verify public DNS:

```powershell
Resolve-DnsName game.your-domain.in -Type A
```

Keep the Traefik Service when updating charts; deleting/recreating it can change
the allocated IP and require a DNS update. Review pinned chart versions periodically
for security fixes. No controllers are installed into your local Docker cluster.

### 6. Activate and verify

```powershell
az aks get-credentials --resource-group $group --name $outputs.aksName.value
kubelogin convert-kubeconfig -l azurecli
# Confirm the context is your new AKS cluster, not Docker Desktop:
kubectl config current-context
kubectl kustomize deploy\azure
# There must be no REPLACE_ values in the rendered output.
kubectl apply -f deploy\argocd\application.yaml
kubectl -n argocd get application gameverse
kubectl -n gameverse get jobs,pods,svc,ingress,certificate
```

Argo CD first runs the migration, then deploys the API/frontend and HTTPS resources.
On first sync, workloads may not exist immediately. Wait for Argo CD to report
`Synced` and `Healthy`, then run:

```powershell
kubectl -n gameverse rollout status deployment/gameverse-api --timeout=300s
kubectl -n gameverse rollout status deployment/gameverse-frontend --timeout=300s
kubectl -n gameverse wait --for=condition=Ready certificate/gameverse-tls --timeout=600s
curl.exe --fail --show-error https://game.your-domain.in/
curl.exe --fail --show-error https://game.your-domain.in/api/categories
curl.exe --head http://game.your-domain.in/
```

Expect valid HTTPS without `-k`, a successful API response, and an HTTP redirect to
HTTPS. If issuance fails, inspect `kubectl -n gameverse describe certificate
gameverse-tls` and `kubectl -n gameverse get orders,challenges`; check public DNS,
port 80 and Let's Encrypt rate limits. Do not disable certificate validation.

For a demo, import the sample question bank once:

```powershell
kubectl -n gameverse exec deployment/gameverse-api -- dotnet GameVerse.Api.dll --seed-demo
```

Register your account in the browser, then promote it explicitly using the command
in the README (replace `docker compose run --rm migrate` with
`kubectl -n gameverse exec deployment/gameverse-api -- dotnet GameVerse.Api.dll`).
Sign in again. Verify two-player gameplay, WebSocket/reconnect behavior and an API
restart with the same saved room. Do not run destructive/local browser acceptance
fixtures against a shared live database.

Record the successful pipeline URL/build ID, image digests, Argo revision, valid
certificate, gameplay/restart results and a tested rollback. These are the live
readiness evidence; template compilation alone cannot establish them.

### Local verification completed

- Bicep infrastructure and environment-bound parameters compile; database/JWT
  parameters are `secureString`.
- Azure Kustomize overlay and all three pinned Helm charts render successfully.
  Traefik's HTTP redirect priority leaves HTTP-01 challenges routable.
- PowerShell syntax and configuration regression tests pass. Mocked-tool checks
  verified bootstrap opt-in, secret transport through stdin, context restoration,
  native-command failure propagation and infrastructure validation-only defaults.
- All eight backend tests pass against an isolated PostgreSQL container, including
  persistence workflows; frontend lint and production build pass.

These checks did **not** contact an Azure subscription, issue a certificate or run
an AKS workload. Azure validation/what-if, quota checks, the hosted pipeline and
live smoke/recovery tests still need to pass in your account.

### Operational limits and credential lifecycle

- Keep **one API replica** with `Recreate`. Never enable API autoscaling or blue/
  green overlap: game writes are coordinated by an in-process lock.
- Kubernetes Secrets are bootstrap copies of Key Vault values, not automatically
  rotated CSI mounts. After a planned vault rotation, rerun bootstrap, then restart
  the API deployment during a maintenance window. For private repositories, rotate
  the repository PAT before expiry using the same bootstrap. Limit access to cluster secrets.
- The demo connection uses the database owner for migrations and runtime. Before
  hosting real customer data, separate migration-owner and least-privilege runtime
  database credentials, add HA, alert routing, and test point-in-time restore.
- Authentication throttling currently sees the frontend proxy IP, so login limits
  are shared by clients behind a frontend pod. Review trusted-proxy/client-IP
  handling before a larger public launch.
- See Monitoring below for Prometheus/Grafana installation; provisioning alone
  does not configure operational alert delivery.
- Clear local secret environment variables when done:
  `Remove-Item Env:\GAMEVERSE_DATABASE_PASSWORD, Env:\GAMEVERSE_JWT_KEY`.
  Never delete database storage as a rollback technique.

## Azure DevOps (optional alternative, not required for GitHub)

The original pipeline remains usable. If choosing this alternative, point
`repoURL` in the Argo CD Application at your Azure Repos HTTPS URL, use a
repository-scoped **Code (Read)** token as `ARGOCD_REPOSITORY_TOKEN` during bootstrap,
and omit `-PublicRepository`. The legacy `AZURE_DEVOPS_READ_PAT` variable is still
accepted for Azure Repos. Use one publisher only.

1. Create an Azure Repos repository and import the project. Exclude `.env`, build
   output, browser traces and credentials.
2. Create a pipeline using [azure-pipelines.yml](azure-pipelines.yml).
3. CI builds/tests .NET against an isolated PostgreSQL service, builds/lints the
   frontend and runs Chromium multiplayer/mobile/admin acceptance tests. It also
   compiles Bicep, renders the Azure overlay/Traefik chart, parses deployment
   PowerShell scripts and runs configuration regression tests.
4. For image publishing, create a Docker Registry service connection called
   `gameverse-acr`, scoped to the target ACR. Set the pipeline parameters
   `acrServiceConnection` and `acrLoginServer` to real values.
5. `publishImages` defaults to **false**. Enable it after configuring permissions.
   It publishes immutable `Build.BuildId` tags for both images, then commits those
   tags to [deploy/k8s/kustomization.yaml](deploy/k8s/kustomization.yaml).
6. Grant the pipeline identity narrowly scoped repository Contribute permission.
   The template uses `persistCredentials` and pushes to `main`; if branch policy
   prohibits direct pushes, change this to a pull-request approval workflow.
7. Configure the Azure Repos main-branch build-validation policy. Do not rely on
   YAML `pr` triggers for Azure Repos.

`[skip ci]` and the manifest-only path exclusion prevent deployment-tag update loops.
Argo CD performs deployment; the pipeline does not run `kubectl apply`.
Git push/rebase conflicts fail visibly instead of force-pushing.
Do not run concurrent publish stages against the same deployment branch: serialize
releases or use a protected deployment repository and approved PRs to avoid an older
build superseding a newer release.

The test database uses an ephemeral generated password. Never publish test logs or
Playwright traces without reviewing them for bearer tokens and test credentials.

## Kubernetes / AKS

The first-deployment workflow above creates a cluster. For an existing cluster,
use the following manual alternative. For AKS, integrate ACR pull access using the cluster's
managed identity. For local Kind/Minikube, load the images or configure an image-pull
secret. Point the database connection at an external PostgreSQL service reachable
from the cluster; production should use managed PostgreSQL with TLS/backups.

1. Create the namespace and provision secrets **before** the first Argo sync:

   ```powershell
   kubectl create namespace gameverse
   # Set these values securely in your terminal/secret manager, not in Git:
   kubectl -n gameverse create secret generic gameverse-secrets `
     --from-literal="database-connection=$env:GAMEVERSE_DATABASE_CONNECTION" `
     --from-literal="jwt-key=$env:GAMEVERSE_JWT_KEY"
   ```

   JWT keys must be random and at least 32 bytes. Managed PostgreSQL connection
   strings should include `SSL Mode=VerifyFull` and a trusted server certificate
   chain. Use Key Vault CSI or External Secrets for production secret delivery;
   the CLI snippet is a local/bootstrap example.

2. Set real image names/tags in the Kustomization. Preview, without deploying:

   ```powershell
   kubectl kustomize deploy\k8s
   ```

3. Configure repository credentials in Argo CD (not in the Application manifest).
   Replace the repository URL in
   [application.yaml](deploy/argocd/application.yaml), then apply it to the existing
   Argo CD instance:

   ```powershell
   kubectl apply -f deploy\argocd\application.yaml
   ```

4. The PreSync Job applies EF migrations before workloads are reconciled. The
   database must exist; migrations create tables, not the managed database service.
   Use backward-compatible migrations because the old API may still run during
   PreSync. Breaking changes require a maintenance window and coordinated shutdown.
5. Verify the deployment:

   ```powershell
   kubectl -n gameverse rollout status deployment/gameverse-api
   kubectl -n gameverse rollout status deployment/gameverse-frontend
   kubectl -n gameverse get pods,svc
   kubectl -n gameverse logs deployment/gameverse-api --tail=100
   kubectl -n gameverse port-forward service/frontend 8080:80
   ```

   Open http://localhost:8080. Import demo questions only for a demo environment:

   ```powershell
   kubectl -n gameverse exec deployment/gameverse-api -- dotnet GameVerse.Api.dll --seed-demo
   ```

6. For public access, use the [Azure HTTPS overlay](deploy/azure/kustomization.yaml)
   and controller bootstrap above. The old
   [ingress.example.yaml](deploy/ingress.example.yaml) is a legacy syntax reference,
   excluded from both deployments; do not install retired ingress-nginx for it.
   If using another maintained controller, adapt its host, TLS and proxy settings.
   Ensure access logs omit query strings on `/hubs` because SignalR may use query
   bearer tokens.

**Do not increase API replicas above one.** Frontend replicas support rolling
updates, but the authoritative game service uses a process-local writer lock.
The API uses `Recreate` to prevent overlap. Expect brief reconnects during releases.
The database retains answers/deadlines, and the clients rejoin/poll after recovery.

## Monitoring

Local setup:

```powershell
docker compose --profile monitoring up -d --no-build
```

- Prometheus scrapes `api:8080/metrics`.
- Grafana provisioning installs the Prometheus datasource and GameVerse dashboard.
- Panels: API availability, completed games, request rate, HTTP p95 latency,
  API working-set memory, API CPU utilization and server error rate.
- CPU/memory panels represent the API **process**, not cluster/node utilization.
  Use kube-prometheus-stack/node-exporter for cluster infrastructure metrics.
- No alert-routing credentials are embedded; configure alert policies separately.

On Kubernetes, install a compatible Prometheus Operator stack first. Adjust the
`release` label in [service-monitor.yaml](deploy/monitoring/service-monitor.yaml)
to the operator's selector, then apply that file. Ensure the Prometheus
ServiceMonitor namespace selector includes `gameverse`. Import the Grafana JSON
dashboard and use a Prometheus datasource UID of `prometheus` (or edit its UID).
The API Service is ClusterIP; do not expose `/metrics` publicly.

## Recovery / rollback

- PostgreSQL is the source of truth. Restart API/frontend containers without
  deleting volumes.
- Revert the image-tag commit to a previously tested tag and let Argo reconcile.
  Record the actual image digest/revision for your release evidence.
- Application rollback does not automatically reverse schema changes. Maintain
  compatible migrations and take a tested database backup before releases.
- JWT keys must remain stable across normal restarts so existing sessions work.
  Rotating the key intentionally invalidates all currently issued tokens.
- During a long API outage, the expired question closes when the API returns.
  Subsequent questions resume from the recovery time, rather than expiring the
  entire game at once.
- Inspect `/ready`, API logs and `X-Request-Id` when diagnosing failures. Database
  failures are logged and surfaced; the UI does not switch to fabricated data.
