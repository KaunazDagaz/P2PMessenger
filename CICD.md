# P2PMessenger CI/CD

[![CI](https://github.com/KaunazDagaz/P2PMessenger/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/KaunazDagaz/P2PMessenger/actions/workflows/ci.yml)
[![Quality Gate Status](https://sonarcloud.io/api/project_badges/measure?project=KaunazDagaz_P2PMessenger&metric=alert_status)](https://sonarcloud.io/summary/new_code?id=KaunazDagaz_P2PMessenger)

P2PMessenger is a serverless peer-to-peer messenger for Windows, Linux and Android. Its build, quality verification, dependency auditing, packaging, signing, release publishing and environment provisioning are automated on GitHub Actions through three workflows - [`.github/workflows/ci.yml`](.github/workflows/ci.yml) for continuous integration, [`.github/workflows/release.yml`](.github/workflows/release.yml) for continuous delivery and [`.github/workflows/infra.yml`](.github/workflows/infra.yml) for Terraform Infrastructure as Code - together with automated weekly dependency updates in [`.github/dependabot.yml`](.github/dependabot.yml).

## Contents

1. [Criterion compliance table](#1-criterion-compliance-table)
2. [Tool choice and configuration files](#2-tool-choice-and-configuration-files)
3. [Pipeline diagrams](#3-pipeline-diagrams)
4. [What is automated and why](#4-what-is-automated-and-why)
5. [Artifacts](#5-artifacts)
6. [Environments and delivery model](#6-environments-and-delivery-model)
7. [Quality, error handling, and security](#7-quality-error-handling-and-security)
8. [Reproducing CI checks locally](#8-reproducing-ci-checks-locally)

## 1. Criterion compliance table

| Claimed in criterion | Where implemented | How to verify |
| --- | --- | --- |
| Pipeline documentation: diagram, tool choice, stage explanations, artifacts list, environments | [`CICD.md`](CICD.md) (Sections 2 to 6) and [`README.md`](README.md#continuous-integration) | Open [`CICD.md`](CICD.md) and [`README.md`](README.md) in the repository |
| CI: Code checks (linting and formatting) | Format check: `dotnet format P2PMessenger.Desktop.slnf --verify-no-changes --no-restore --verbosity normal` with [`.editorconfig`](.editorconfig) in [`ci.yml`](.github/workflows/ci.yml) (`desktop` → `Check format`) and `dotnet format P2PMessenger.Desktop.slnf --verify-no-changes --no-restore` in [`release.yml`](.github/workflows/release.yml) (`verify` → `Check format`). Static linting: Roslyn analyzers (`AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild=true`, `TreatWarningsAsErrors=true`) in [`Directory.Build.props`](Directory.Build.props) | Inspect the Job Summary and the `Check format` and `Build` steps in any `CI` workflow run, or run `dotnet format P2PMessenger.Desktop.slnf --verify-no-changes` and `dotnet build P2PMessenger.Desktop.slnf -c Release` locally |
| CI: Build | Release Desktop build on `windows-latest` and `ubuntu-latest` ([`ci.yml`](.github/workflows/ci.yml), `desktop` → `Build`) and Debug Android APK build with embedded assemblies on `ubuntu-latest` ([`ci.yml`](.github/workflows/ci.yml), `android` → `Build`) | Inspect the `Desktop (windows-latest)`, `Desktop (ubuntu-latest)` and `Android` jobs in GitHub Actions |
| CI: Automated testing (unit, integration, UI, end-to-end) | 9 test projects (2,159 tests: unit tests for Core, Storage, Application, Transport, Desktop and Android; loopback `Integration` tests; Avalonia.Headless `UI` tests; full multi-app `E2E` tests) run via `dotnet test --solution P2PMessenger.Desktop.slnf --configuration Release --no-build --results-directory TestResults` on Windows and Linux ([`ci.yml`](.github/workflows/ci.yml), `desktop` → `Test`; [`release.yml`](.github/workflows/release.yml), `verify` → `Test`) | Inspect the Job Summary, `Test` step logs (per-project test counts) and the `test-results-Windows` / `test-results-Linux` artifacts on any `CI` run |
| Automated triggers (`push`, `pull_request`, manual) | [`ci.yml`](.github/workflows/ci.yml) triggers automatically on every `push` and `pull_request` and supports manual triggers via `workflow_dispatch`; [`release.yml`](.github/workflows/release.yml) triggers automatically on SemVer tags (`v[0-9]+.[0-9]+.[0-9]+` and `v[0-9]+.[0-9]+.[0-9]+-*`) and supports manual dry-run triggers via `workflow_dispatch` | Check the `on:` blocks of [`ci.yml`](.github/workflows/ci.yml) and [`release.yml`](.github/workflows/release.yml) and the repository's Actions run history |
| Dependency caching | `actions/setup-dotnet` with `cache: true` and `cache-dependency-path: '**/packages.lock.json'` (Desktop) or `src/P2PMessenger.Android/packages.lock.json` (Android), combined with `RestorePackagesWithLockFile=true` in [`Directory.Build.props`](Directory.Build.props) and `dotnet restore --locked-mode` in both workflows | Inspect `Set up .NET` and `Restore` logs in GitHub Actions (`Cache restored`) |
| Artifacts produced | CI uploads `test-results-Windows`, `test-results-Linux`, `coverage-report`, `desktop-Windows`, `desktop-Linux` and `android-apk`. Release uploads `release-windows`, `release-linux`, `release-android` and `release-bundle`, and publishes the Windows installer `.exe`, Windows portable `.zip`, Linux `.tar.gz`, signed universal Android `.apk`, `THIRD-PARTY-NOTICES.txt`, `signing-certificate-sha256.txt` and `SHA256SUMS.txt` | Open the Artifacts section of any `CI` or `Release` run and the repository's GitHub Releases page |
| CD: Automated deployment / release publishing | [`release.yml`](.github/workflows/release.yml) builds self-contained Windows and Linux packages and a trimmed, R8-shrunk, signed universal Android APK with pinned Tor bundles, verifies them, generates SHA-256 checksums and release notes, and publishes a GitHub Release via `gh release create --verify-tag` (marking `-` versions with `--prerelease`). See [Section 6](#6-environments-and-delivery-model) for the serverless P2P rationale | Inspect [`release.yml`](.github/workflows/release.yml) (`publish` job), `Release` workflow runs and published GitHub Releases (e.g. `v1.0.0`) |
| Quality and error handling: fail on build, format, test, coverage or security errors | Every step fails on non-zero exit code; `TreatWarningsAsErrors=true` fails on compiler and Roslyn analyzer warnings; `dotnet format --verify-no-changes` fails on style drift; `coverage` fails when merged desktop line coverage is below `70 %` (`COVERAGE_THRESHOLD: 70`); vulnerability checks fail on any vulnerable transitive package | Inspect [`ci.yml`](.github/workflows/ci.yml), [`Directory.Build.props`](Directory.Build.props), and historical failed runs on the Actions tab |
| Quality and error handling: clear logs and reports (test counts, linter, coverage) | `DOTNET_NOLOGO: true`, named jobs and steps, `--verbosity normal` format logs, and structured `$GITHUB_STEP_SUMMARY` entries showing format check status, MSBuild/Roslyn warning and error counts, per-OS test totals (`total`, `succeeded`, `failed`, `skipped`, `duration`), vulnerability scan results, and `ReportGenerator` (`5.6.1`, pinned in [`.config/dotnet-tools.json`](.config/dotnet-tools.json)) per-assembly coverage alongside the `coverage-report` HTML artifact | Open any `CI` run's Summary page (format, build, test, vulnerability and coverage tables) and expand `Check format`, `Build`, `Test` and `Check for vulnerable packages` |
| Quality and error handling: cancel deployment on failed build and verify output | In [`release.yml`](.github/workflows/release.yml), `windows`, `linux` and `android` require `needs: [version, verify]`, and `publish` requires `needs: [version, windows, linux, android]`, canceling release creation on any failure. Post-packaging verification runs [`tools/verify-release.ps1`](tools/verify-release.ps1) (required binaries, Tor executables, licenses, zero `.pdb`, zero prohibited tools, all 3 Android ABIs, 16 KB ELF64 alignment), Microsoft Authenticode verification on `vc_redist.x64.exe`, and `apksigner verify --print-certs` on the signed APK | Inspect the job dependency graph and verification steps in [`release.yml`](.github/workflows/release.yml) and any `Release` run |
| Security: secrets management and zero secrets in repository | Android signing secrets (`ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`) live exclusively in the GitHub `production` environment. The keystore is decoded to `$RUNNER_TEMP/release.keystore` with `chmod 600` and removed unconditionally (`if: always()`). [`.gitignore`](.gitignore) excludes `*.keystore`, `*.jks`, `*.p12`, `*.pfx` and `.env` | Inspect [`release.yml`](.github/workflows/release.yml) (`android` job) and search the repository for keystores, tokens or passwords (zero present) |
| Security: static security analysis and supply-chain hardening | `dotnet list package --vulnerable --include-transitive --no-restore` fails CI and Release on Desktop and Android; `NuGetAudit=true` (`NuGetAuditMode=all`, `NuGetAuditLevel=low`) runs on restore/build ([`Directory.Build.props`](Directory.Build.props)); Roslyn security analyzers run as errors; all GitHub Actions are pinned to 40-character commit SHAs; workflows default to `permissions: contents: read` (`contents: write` only on `publish`) with `persist-credentials: false`; [`tools/get-tor.ps1`](tools/get-tor.ps1) checks OpenPGP signatures and pinned SHA-256 hashes of Tor bundles; [`.github/dependabot.yml`](.github/dependabot.yml) proposes weekly updates | Inspect `Check for vulnerable packages` in [`ci.yml`](.github/workflows/ci.yml) and [`release.yml`](.github/workflows/release.yml), [`Directory.Build.props`](Directory.Build.props), [`tools/get-tor.ps1`](tools/get-tor.ps1) and [`.github/dependabot.yml`](.github/dependabot.yml) |
| Restrictions: no manual artifact uploads, no secrets in repo, multi-job config, tests present, documented, automated CD | Artifacts are built and uploaded exclusively by GitHub Actions; zero secrets are committed; `ci.yml` defines 4 jobs across Windows and Linux (`Desktop`, `Coverage`, `Android`, `SonarQube Cloud`) and `release.yml` defines 6 jobs with DAG dependencies; 2,159 automated tests run on every change; pipeline documentation lives in [`CICD.md`](CICD.md) and [`README.md`](README.md); releases publish automatically from Git tags | Inspect [`ci.yml`](.github/workflows/ci.yml), [`release.yml`](.github/workflows/release.yml), commit/PR history and the Releases page |

### Maximum requirements: Direction 4 - Quality gates

| Claimed in criterion | Where implemented | How to verify |
| --- | --- | --- |
| SonarQube / SonarCloud analysis | [`ci.yml`](.github/workflows/ci.yml) (`sonar` job) using `dotnet-sonarscanner` (`12.1.0`, pinned in [`.config/dotnet-tools.json`](.config/dotnet-tools.json)) with GitHub Actions OIDC secretless authentication (`SonarSource/sonarqube-auth-action`, job-scoped `id-token: write`), enforcing `sonar.qualitygate.wait=true` against SonarQube Cloud project `KaunazDagaz_P2PMessenger` (`kaunazdagaz`) | Inspect the `SonarQube Cloud` job in GitHub Actions and open the [SonarQube Cloud dashboard](https://sonarcloud.io/summary/new_code?id=KaunazDagaz_P2PMessenger) |
| Test coverage > 70 % | Enforced as a hard CI gate in [`ci.yml`](.github/workflows/ci.yml) (`coverage` job fails under `COVERAGE_THRESHOLD: 70`; measured 88.3 % across all six desktop assemblies and 92.0 % across the four back-end libraries) and uploaded to SonarQube Cloud via `ReportGenerator` (`-reporttypes:SonarQube`, `sonar.coverageReportPaths`) | Inspect the `Coverage` job summary (`Line coverage of the desktop solution`) and the Coverage panel on SonarQube Cloud |
| Code smells, bugs, vulnerabilities | Analyzed by SonarQube Cloud (`Sonar way` Quality Gate: Reliability, Security and Maintainability ratings plus Security Hotspots) alongside Roslyn analyzers (`AnalysisLevel=latest-recommended`, `TreatWarningsAsErrors=true` in [`Directory.Build.props`](Directory.Build.props)) and `dotnet list package --vulnerable --include-transitive` | Inspect Issues and Security Hotspots on SonarQube Cloud and the `Build` and `Check for vulnerable packages` steps in CI |
| PR quality rules (successful pipeline and pull-request workflow) | Changes merge into `main` through pull requests checked by GitHub Actions status checks (`Desktop (windows-latest)`, `Desktop (ubuntu-latest)`, `Coverage`, `Android`, `SonarQube Cloud`) and protected branch/ruleset rules configured on `main` | Inspect the repository's pull-request history and GitHub branch protection / ruleset settings on `main` |

### Maximum requirements: Direction 5 — Infrastructure as Code

| Claimed in criterion | Where implemented | How to verify |
| --- | --- | --- |
| Terraform | [`infra/terraform/`](infra/terraform) (`versions.tf`, `variables.tf`, `main.tf`, `outputs.tf`) using the official `integrations/github` (`~> 6.13.0`) provider, validated on every change by [`.github/workflows/infra.yml`](.github/workflows/infra.yml) (`hashicorp/setup-terraform`, SHA-pinned) and kept up to date by [`.github/dependabot.yml`](.github/dependabot.yml) | Inspect [`infra/terraform/`](infra/terraform), [`.github/workflows/infra.yml`](.github/workflows/infra.yml) and `Infrastructure` workflow runs |
| Automated environment creation | [`.github/workflows/infra.yml`](.github/workflows/infra.yml) (`validate` job on `push`/`pull_request` + `provision` job via `workflow_dispatch` running idempotent `terraform plan` / `terraform apply` with the `INFRA_GITHUB_TOKEN` GitHub Secret) automatically creates and reconciles the `dev`, `test` and `production` GitHub Actions environments, deployment branch/tag policies and environment variables, protected by `lifecycle { prevent_destroy = true }` | Run `Infrastructure` (`workflow_dispatch` with `plan` or `apply`) and inspect GitHub **Settings → Environments** |
| Versioned environments | [`infra/terraform/environments/dev.tfvars`](infra/terraform/environments/dev.tfvars), [`test.tfvars`](infra/terraform/environments/test.tfvars) and [`production.tfvars`](infra/terraform/environments/production.tfvars) tracked in Git with SemVer-validated `environment_version` (`1.0.0`) written to each GitHub Environment as `ENVIRONMENT_VERSION`, `ENVIRONMENT_TIER`, `BUILD_CONFIGURATION` and `SIGNING_MODE` variables | Inspect the `.tfvars` files in Git history and the Environment Variables shown in GitHub **Settings → Environments** |

## 2. Tool choice and configuration files

**GitHub Actions** is used as the CI/CD platform because:

- It integrates natively with the GitHub repository (`KaunazDagaz/P2PMessenger`), pull requests, status badges, commit history and GitHub Releases.
- It provides both **`windows-latest`** and **`ubuntu-latest`** hosted runners, which are required to build and test the cross-platform .NET 10 Desktop client (including Windows-only DPAPI tests and Inno Setup packaging) alongside the Linux desktop package and Android APK.
- It provides built-in dependency caching, downloadable build/coverage artifacts, environment-scoped secrets (`production`) and the `gh` CLI for automated release publication without operating separate CI servers.
- **Dependabot** integrates directly with GitHub Actions to open weekly pull requests for NuGet packages, the .NET SDK and GitHub Action versions, each validated automatically by `ci.yml`.

### Configuration and automation files

| File | Role |
| --- | --- |
| [`.github/workflows/ci.yml`](.github/workflows/ci.yml) | Continuous integration: Desktop (Windows and Linux), merged coverage gate (`>= 70 %`), Android Debug build and SonarQube Cloud Quality Gate on every `push`, `pull_request` and manual `workflow_dispatch` |
| [`.github/workflows/release.yml`](.github/workflows/release.yml) | Continuous delivery: semantic versioning, verification gate, self-contained Windows/Linux packaging, signed universal Android Release APK, checksums and GitHub Release publishing |
| [`.github/workflows/infra.yml`](.github/workflows/infra.yml) | Infrastructure as Code: validates Terraform formatting and schema on `push`/`pull_request` and provisions versioned GitHub Actions environments via `workflow_dispatch` |
| [`.github/dependabot.yml`](.github/dependabot.yml) | Weekly automated dependency update pull requests for NuGet, .NET SDK, Terraform providers and GitHub Actions |
| [`infra/terraform/`](infra/terraform) | Terraform configuration (`versions.tf`, `variables.tf`, `main.tf`, `outputs.tf`) and versioned environment definitions (`environments/dev.tfvars`, `test.tfvars`, `production.tfvars`) managing GitHub Actions environments |
| [`Directory.Build.props`](Directory.Build.props) | Shared MSBuild quality and security rules: `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild=true`, `TreatWarningsAsErrors=true`, `Deterministic=true`, `RestorePackagesWithLockFile=true`, `NuGetAudit=true` |
| [`.editorconfig`](.editorconfig) | Formatting and C# code-style rules enforced by `dotnet format --verify-no-changes` and Roslyn analyzers |
| [`global.json`](global.json) | Pins the .NET SDK (`10.0.404`, `rollForward: patch`) and configures `Microsoft.Testing.Platform` |
| [`.config/dotnet-tools.json`](.config/dotnet-tools.json) | Pins `dotnet-reportgenerator-globaltool` (`5.6.1`) and `dotnet-sonarscanner` (`12.1.0`) for coverage merging and SonarQube Cloud analysis |
| [`tools/get-tor.ps1`](tools/get-tor.ps1) | Downloads pinned Tor Expert Bundles and verifies each archive's OpenPGP signature and SHA-256 hash |
| [`tools/verify-release.ps1`](tools/verify-release.ps1) | Automated release gate verifying Desktop packages (required binaries, Tor, licenses, zero `.pdb`, no prohibited tools) and Android APKs (3 ABIs, native libraries, zero `.pdb`, 16 KB ELF64 alignment) |
| [`tools/windows-installer.iss`](tools/windows-installer.iss) | Inno Setup script producing the Windows x64 installer with VC++ Redistributable detection and bundled installation |

## 3. Pipeline diagrams

### 3.1 Continuous integration (`ci.yml`)

```mermaid
flowchart LR
    trigger["Trigger: push, pull_request or workflow_dispatch"] --> win
    trigger --> lin
    trigger --> andr
    trigger --> sonar

    subgraph desktop_matrix["Desktop matrix (fail-fast: false)"]
        win["Desktop (windows-latest)<br/>1. Locked restore (cached)<br/>2. dotnet format --verify-no-changes<br/>3. Release build (warnings as errors)<br/>4. 2,159 tests + Coverlet<br/>5. Upload test-results & desktop-Windows"]
        lin["Desktop (ubuntu-latest)<br/>1. Locked restore (cached)<br/>2. dotnet format --verify-no-changes<br/>3. Release build (warnings as errors)<br/>4. 2,159 tests + Coverlet<br/>5. Vulnerable package scan<br/>6. Upload test-results & desktop-Linux"]
    end

    win --> cov
    lin --> cov

    cov["Coverage (ubuntu-latest)<br/>1. Download test-results-Linux<br/>2. ReportGenerator merge<br/>3. Write Job Summary & upload HTML<br/>4. Fail if line coverage < 70%"]

    andr["Android (ubuntu-latest)<br/>1. JDK 21 + .NET android workload<br/>2. Locked restore (cached)<br/>3. Install Android SDK (3x retry)<br/>4. Debug APK build (embedded assemblies)<br/>5. Vulnerable package scan<br/>6. Upload android-apk"]

    sonar["SonarQube Cloud (ubuntu-latest)<br/>1. Full checkout + JDK 21 + .NET<br/>2. OIDC auth (sonarqube-auth-action)<br/>3. dotnet-sonarscanner begin<br/>4. Release build + 2,159 tests<br/>5. ReportGenerator SonarQube XML<br/>6. Upload & Quality Gate wait"]
```

### 3.2 Release pipeline (`release.yml`)

```mermaid
flowchart TD
    trigger["Trigger: tag vX.Y.Z / vX.Y.Z-*<br/>or manual workflow_dispatch dry-run"] --> ver
    trigger --> verify

    ver["Resolve version (ubuntu-latest)<br/>Parse SemVer, AssemblyVersion,<br/>Android versionCode, prerelease flag"]
    verify["Format and test (ubuntu-latest)<br/>Locked restore (cached), dotnet format,<br/>Release build, 2,159 tests, vuln scan"]

    ver --> win
    ver --> lin
    ver --> andr
    verify --> win
    verify --> lin
    verify --> andr

    win["Windows x64 (windows-latest)<br/>1. get-tor.ps1 (GPG + SHA-256)<br/>2. Publish self-contained + notices<br/>3. verify-release.ps1 & portable .zip<br/>4. Download & Authenticode-check vc_redist<br/>5. Build Inno Setup installer (.exe)<br/>6. Upload release-windows"]

    lin["Linux x64 (ubuntu-latest)<br/>1. get-tor.ps1 (GPG + SHA-256)<br/>2. Publish self-contained + notices<br/>3. verify-release.ps1<br/>4. Package .tar.gz<br/>5. Upload release-linux"]

    andr["Android APK (ubuntu-latest, env: production)<br/>1. JDK 21 + .NET android + 3x Tor bundles<br/>2. Restore, SDK install (3x retry), vuln scan<br/>3. Decode keystore (production secrets, chmod 600)<br/>4. Publish trimmed + R8 Release APK<br/>5. Remove keystore (if: always)<br/>6. verify-release.ps1 (16 KB ELF) & apksigner<br/>7. Upload release-android"]

    win --> pub
    lin --> pub
    andr --> pub

    pub["Publish release (ubuntu-latest, env: production, contents: write)<br/>1. Download all platform artifacts<br/>2. Copy THIRD-PARTY-NOTICES.txt & generate SHA256SUMS.txt<br/>3. Assemble release-notes.md & upload release-bundle<br/>4. If tag push: gh release create --verify-tag"]
```

### 3.3 Infrastructure as Code pipeline (`infra.yml`)

```mermaid
flowchart LR
    trigger["Trigger: push/PR on infra/terraform<br/>or manual workflow_dispatch"] --> val
    val["Validate Terraform (ubuntu-latest)<br/>1. hashicorp/setup-terraform<br/>2. terraform fmt -check -recursive<br/>3. terraform init -backend=false<br/>4. terraform validate & .tfvars check"]
    val --> prov["Provision environments (workflow_dispatch: plan/apply)<br/>1. Verify INFRA_GITHUB_TOKEN secret<br/>2. Idempotent import of existing resources<br/>3. terraform plan or apply for dev, test, production<br/>4. Write versioned summary to Job Summary"]
```

## 4. What is automated and why

| Stage | Workflow / Job | Tool or command | Why it is automated |
| --- | --- | --- | --- |
| Concurrency control | `ci.yml` (workflow-level) | `concurrency` with `cancel-in-progress` on non-`main` refs | Cancels obsolete runs when new commits are pushed to a branch or pull request, saving runner time while never interrupting `main` |
| Locked restore and caching | `ci.yml` (`desktop`, `android`); `release.yml` (`verify`, `windows`, `linux`, `android`) | `actions/setup-dotnet` (`cache: true`, `packages.lock.json`) + `dotnet restore --locked-mode` | Speeds up CI runs and guarantees deterministic dependency graphs across developer machines and runners |
| Code formatting check | `ci.yml` (`desktop`); `release.yml` (`verify`) | `dotnet format P2PMessenger.Desktop.slnf --verify-no-changes --no-restore --verbosity normal` (with status written to `$GITHUB_STEP_SUMMARY` in `ci.yml`) | Prevents style drift and unformatted code from entering `main` or a release |
| Static linting and compilation | `ci.yml` (`desktop`, `android`); `release.yml` (`verify`, platform jobs) | `dotnet build` with `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild=true`, `TreatWarningsAsErrors=true` | Catches compiler errors, nullability issues, code-style violations and Roslyn security/quality warnings on Windows, Linux and Android |
| Automated test suite | `ci.yml` (`desktop`); `release.yml` (`verify`) | `dotnet test --solution P2PMessenger.Desktop.slnf --configuration Release --no-build` | Verifies 2,159 unit, integration, headless UI and multi-app end-to-end tests on both Windows and Linux before merge or release |
| Dependency vulnerability scan | `ci.yml` (`desktop` Linux, `android`); `release.yml` (`verify`, `android`) | `dotnet list ... package --vulnerable --include-transitive --no-restore` and MSBuild `NuGetAudit` | Blocks merges and releases if any direct or transitive NuGet package has a known vulnerability |
| Coverage merge and threshold gate | `ci.yml` (`coverage`) | `dotnet reportgenerator` (`5.6.1`) + shell check against `COVERAGE_THRESHOLD: 70` | Merges Cobertura reports from all 9 test projects into one Job Summary and HTML report, failing CI if desktop line coverage drops below 70 % |
| SonarQube Cloud static analysis and Quality Gate | `ci.yml` (`sonar`) | `SonarSource/sonarqube-auth-action` (OIDC) + `dotnet-sonarscanner` (`12.1.0`) + `ReportGenerator` (`-reporttypes:SonarQube`) + `sonar.qualitygate.wait=true` | Continuously audits bugs, vulnerabilities, code smells, security hotspots and merged coverage on SonarQube Cloud and fails CI if the Quality Gate does not pass |
| Resilient Android SDK installation | `ci.yml` (`android`); `release.yml` (`android`) | `dotnet build src/P2PMessenger.Android -t:InstallAndroidDependencies` (up to 3 attempts, 15 s / 30 s backoff, 10 min timeout) | Tolerates transient download failures from upstream Android SDK feeds while failing cleanly if installation cannot succeed |
| Version and `versionCode` resolution | `release.yml` (`version`) | Regex validation of SemVer tag or dry-run input; computes `AssemblyVersion`, `is_prerelease` and `android_version_code` (`max(1, MAJOR*10000 + MINOR*100 + PATCH)`) | Guarantees monotonic Android upgrade codes and consistent version metadata across Windows, Linux and Android binaries |
| Verified Tor bundle acquisition | `release.yml` (`windows`, `linux`, `android`) | `pwsh -File tools/get-tor.ps1` | Keeps large third-party binaries out of Git while verifying OpenPGP signatures and pinned SHA-256 hashes before bundling |
| Self-contained Desktop packaging | `release.yml` (`windows`, `linux`) | `dotnet publish --self-contained true`, `Compress-Archive`, `tar -czf`, `ISCC.exe` (`tools/windows-installer.iss`) with Authenticode-verified `vc_redist.x64.exe` | Produces reproducible portable archives and a one-file Windows installer without manual build steps |
| Signed Android Release APK build | `release.yml` (`android`, `production` env) | `dotnet publish -c Release` (partial IL trimming, R8 shrinking, 3 ABIs) signed with keystore from GitHub Secrets, followed by `rm -f` (`if: always()`) | Ensures consistent release signing for sideloaded upgrades without ever committing the keystore or leaving it on the runner |
| Post-packaging verification | `release.yml` (`windows`, `linux`, `android`) | `tools/verify-release.ps1` and `apksigner verify --print-certs` | Validates required files, Tor binaries, license notices, absence of `.pdb` or pluggable transports, all 3 Android ABIs, 16 KB ELF64 alignment and APK signature before publication |
| Checksums and GitHub Release creation | `release.yml` (`publish`, `production` env) | `sha256sum`, generated `release-notes.md`, `gh release create --verify-tag` | Eliminates manual uploads and publishes verified binaries, notices, signing certificate digest and `SHA256SUMS.txt` atomically |
| Terraform IaC validation | `infra.yml` (`validate`) | `terraform fmt -check -recursive`, `terraform init -backend=false`, `terraform validate` | Ensures every change to `infra/terraform/` is formatted, syntactically valid and preserves all versioned `.tfvars` definitions |
| Automated versioned environment provisioning | `infra.yml` (`provision`) | `terraform plan` / `terraform apply` with idempotent `terraform import` and `INFRA_GITHUB_TOKEN` | Creates and reconciles `dev`, `test` and `production` GitHub environments, deployment branch/tag policies and `ENVIRONMENT_VERSION` variables without manual UI drift |
| Dependency maintenance | `.github/dependabot.yml` | Dependabot (`weekly` for `nuget`, `dotnet-sdk`, `terraform`, `github-actions`) | Keeps libraries, SDK patches, Terraform providers and SHA-pinned Actions current through CI-checked pull requests |

## 5. Artifacts

### CI artifacts (`ci.yml`)

| Artifact name | Producer job | When uploaded | Contents and purpose |
| --- | --- | --- | --- |
| `test-results-Windows` | `desktop` (`windows-latest`) | Always (unless canceled) | Coverlet Cobertura XML coverage reports from the Windows test run |
| `test-results-Linux` | `desktop` (`ubuntu-latest`) | Always (unless canceled) | Coverlet Cobertura XML coverage reports from the Linux test run (consumed by `coverage`) |
| `coverage-report` | `coverage` (`ubuntu-latest`) | Always (unless canceled) | Merged ReportGenerator HTML dashboard, `Summary.txt`, `SummaryGithub.md` and `Cobertura.xml` |
| `desktop-Windows` | `desktop` (`windows-latest`) | Pull requests, `main` and `workflow_dispatch` | Compiled Release Desktop output (`src/P2PMessenger.Desktop/bin/Release/net10.0/`) |
| `desktop-Linux` | `desktop` (`ubuntu-latest`) | Pull requests, `main` and `workflow_dispatch` | Compiled Release Desktop output for Linux |
| `android-apk` | `android` (`ubuntu-latest`) | Pull requests, `main` and `workflow_dispatch` | Debug APK with embedded assemblies signed with an ephemeral debug key |

### Release artifacts (`release.yml`)

Intermediate workflow artifacts (`release-windows`, `release-linux`, `release-android`) are consolidated by the `publish` job into the `release-bundle` workflow artifact (produced on both tag runs and `workflow_dispatch` dry-runs) and, on SemVer tag pushes, published as the following GitHub Release assets:

| Asset | Platform / Scope | Description |
| --- | --- | --- |
| `P2PMessenger-<version>-win-x64-setup.exe` | Windows x64 | Inno Setup installer that detects missing Visual C++ Redistributable (x64) and offers the bundled Microsoft-signed `vc_redist.x64.exe` |
| `P2PMessenger-<version>-win-x64.zip` | Windows x64 | Portable self-contained Windows package with bundled Tor and license notices |
| `P2PMessenger-<version>-linux-x64.tar.gz` | Linux x64 | Portable self-contained Linux package with bundled Tor and license notices |
| `P2PMessenger-<version>-android.apk` | Android (API 26+) | Signed universal Release APK (`arm64-v8a`, `armeabi-v7a`, `x86_64`) with partial trimming, R8 shrinking, bundled `libTor.so` and 16 KB ELF alignment |
| `THIRD-PARTY-NOTICES.txt` | All platforms | Direct and transitive third-party software and license notices |
| `signing-certificate-sha256.txt` | Android | SHA-256 fingerprint of the Android release signing certificate |
| `SHA256SUMS.txt` | All assets | Deterministic SHA-256 checksums for every file in the release |

Verifying downloaded release files:

```bash
sha256sum -c SHA256SUMS.txt
apksigner verify --print-certs P2PMessenger-<version>-android.apk
```

On Windows PowerShell, compare `(Get-FileHash <file> -Algorithm SHA256).Hash` against `SHA256SUMS.txt`.

## 6. Environments and delivery model

| Environment | Where it runs | Trigger | Build configuration | Secrets and signing | Output / Purpose |
| --- | --- | --- | --- | --- | --- |
| **Dev** | Local developer workstation | Manual `dotnet build`, `dotnet test`, `dotnet run` | `Debug` (Desktop and Android), isolated `--data` folder, Debug network diagnostics page enabled | None (no production keystore; optional local Android debug signing) | Fast local development, debugging and manual device testing |
| **Test** | GitHub Actions hosted runners (`windows-latest`, `ubuntu-latest`) | Automatic on every `push` and `pull_request` plus manual `workflow_dispatch` (`ci.yml`), and manual `workflow_dispatch` dry-runs (`release.yml`) | `Release` Desktop builds, `Debug` Android APK with embedded assemblies, or full dry-run release build | No production release publication; CI APKs use ephemeral debug keys; dry-runs skip `gh release create` | Automated regression testing (2,159 tests), format/lint/vulnerability checks, 70 % coverage gate, downloadable test artifacts and release rehearsal |
| **Production** | GitHub Actions `production` environment (`ubuntu-latest` + `windows-latest`) | SemVer tag push (`vX.Y.Z` or `vX.Y.Z-*` for pre-releases) | `Release` self-contained Desktop builds and trimmed/R8 Release Android APK | Android release signing keystore and passwords stored exclusively in GitHub `production` environment secrets | Verified, signed cross-platform release packages, checksums and signing fingerprint published automatically to GitHub Releases |

All three environments (`dev`, `test` and `production`) are versioned as Terraform variable files under [`infra/terraform/environments/`](infra/terraform/environments) (`dev.tfvars`, `test.tfvars`, `production.tfvars`) and provisioned through [`.github/workflows/infra.yml`](.github/workflows/infra.yml).

### Why CD publishes signed release packages instead of deploying a server

P2PMessenger is intentionally decentralized and serverless: messages travel directly between users' devices over a local Wi-Fi network or Tor onion services, and there is no backend API server, central database or hosted web application. Because there is no server infrastructure to deploy to (such as a web host, Docker server or Kubernetes cluster), Continuous Delivery targets automated, verified **release artifact publishing** to GitHub Releases - directly matching the criterion's allowance for publishing artifacts as CD.

Before any asset is published, `release.yml` enforces automated pre-release verification (`verify` test/format/vulnerability gate, `tools/verify-release.ps1`, Authenticode verification on `vc_redist.x64.exe` and `apksigner verify --print-certs`), and maintainers can rehearse the entire release pipeline at any time via `workflow_dispatch` without creating a public release.

## 7. Quality, error handling, and security

### Fail-fast gates and deployment cancellation

- **Build and lint failures:** `Directory.Build.props` enables `TreatWarningsAsErrors=true`, `EnforceCodeStyleInBuild=true` and `AnalysisLevel=latest-recommended`. Any compiler error, Roslyn analyzer warning or `dotnet format --verify-no-changes` mismatch fails the job immediately.
- **Test, coverage and Quality Gate failures:** Any failing test among the 2,159 automated tests fails `desktop` (in `ci.yml`) or `verify` (in `release.yml`). In `ci.yml`, `coverage` runs only after `desktop` passes and fails if merged line coverage across non-test desktop assemblies is below `70 %`, while `sonar` waits for SonarQube Cloud (`sonar.qualitygate.wait=true`) and fails if the Quality Gate does not pass.
- **Canceling broken releases:** In `release.yml`, `windows`, `linux` and `android` declare `needs: [version, verify]`, and `publish` declares `needs: [version, windows, linux, android]`. If formatting, tests, vulnerability checks, Tor verification, packaging, `verify-release.ps1`, Authenticode verification or `apksigner` fails on any platform, `publish` is skipped and no partial GitHub Release is created.
- **Transient network resilience:** Installing Android SDK components retries up to 3 times with 15- and 30-second delays and a 10-minute timeout before failing.

### Test and coverage baseline

On Windows (`Release` build, 2026-11-28), 2,159 tests ran: 2,138 passed, 0 failed and 21 were skipped (platform-specific Linux/Secret Service tests or optional real-Tor tests). Merged coverage from ReportGenerator was:

- **Four back-end libraries:** **92.0 %** line coverage (**81.6 %** branch coverage) - `P2PMessenger.Core` 93.5 %, `P2PMessenger.Storage` 93.7 %, `P2PMessenger.Application` 92.6 %, `P2PMessenger.Transport` 88.5 %.
- **All six desktop assemblies (the CI gate scope):** **88.3 %** line coverage (**79.4 %** branch coverage) - including `P2PMessenger.UI` 85.2 % and `P2PMessenger.Desktop` 33.3 % (well above the enforced 70 % threshold).

### Security controls

- **Secrets isolation:** Signing credentials (`ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`) are stored only in GitHub Secrets under the `production` environment. The workflow fails fast if secrets are missing on a real tag push, writes the decoded keystore to `$RUNNER_TEMP/release.keystore` with `chmod 600`, and deletes it unconditionally with `if: always()`.
- **OIDC secretless analysis:** The `sonar` job authenticates to SonarQube Cloud via GitHub Actions OpenID Connect (`SonarSource/sonarqube-auth-action`, pinned by commit SHA) with `id-token: write` scoped strictly to that job, running on `main` and same-repository pull requests targeting `main` (skipping non-`main` branch pushes and external fork pull requests) and eliminating any long-lived static `SONAR_TOKEN` secret.
- **Infrastructure provisioning safety:** Terraform provisioning uses a repository-scoped fine-grained GitHub token stored only in the `INFRA_GITHUB_TOKEN` repository secret, protects every managed GitHub environment with `lifecycle { prevent_destroy = true }` so existing production signing secrets cannot be deleted, and excludes `.terraform/` and `*.tfstate*` in [`.gitignore`](.gitignore).
- **No credentials in Git:** [`.gitignore`](.gitignore) excludes `*.keystore`, `*.jks`, `*.p12`, `*.pfx` and `.env`, and no keys, passwords or tokens exist in source or YAML files.
- **Static vulnerability scanning:** Both `ci.yml` and `release.yml` fail if `dotnet list ... package --vulnerable --include-transitive --no-restore` reports any vulnerable package for Desktop or Android, complemented by MSBuild `NuGetAudit` (`all`, `low`) and weekly Dependabot pull requests.
- **Supply-chain hardening:** Every third-party GitHub Action is pinned to a full 40-character commit SHA. Both workflows set top-level `permissions: contents: read` (granting `contents: write` strictly to the `publish` job in `release.yml`) and `persist-credentials: false` on every `actions/checkout`. Downloaded Tor Expert Bundles are verified against the Tor Browser Developers' OpenPGP key and pinned SHA-256 hashes, and `vc_redist.x64.exe` is verified via `Get-AuthenticodeSignature` against Microsoft Corporation.

## 8. Reproducing CI checks locally

Run the same checks that `ci.yml` executes from the repository root:

```powershell
dotnet restore P2PMessenger.Desktop.slnf --locked-mode
dotnet format P2PMessenger.Desktop.slnf --verify-no-changes --no-restore
dotnet build P2PMessenger.Desktop.slnf --configuration Release --no-restore
Remove-Item -Recurse -Force TestResults -ErrorAction SilentlyContinue
dotnet test --solution P2PMessenger.Desktop.slnf --configuration Release --no-build --results-directory TestResults
dotnet list P2PMessenger.Desktop.slnf package --vulnerable --include-transitive --no-restore
dotnet tool restore
dotnet reportgenerator "-reports:TestResults/*.xml" "-targetdir:TestResults/coverage" "-reporttypes:Html;TextSummary" "-assemblyfilters:+P2PMessenger.*;-*.Tests"
```

To verify a packaged Desktop folder/zip or Release APK with the same release gate used in `release.yml`:

```powershell
pwsh -File tools/verify-release.ps1 -Mode Desktop -Path <publish-folder-or-zip> -Platform win-x64
pwsh -File tools/verify-release.ps1 -Mode Apk -Path <release.apk>
```

To validate the Terraform Infrastructure as Code definitions locally:

```powershell
terraform -chdir=infra/terraform fmt -check -recursive
terraform -chdir=infra/terraform init -backend=false
terraform -chdir=infra/terraform validate
```
