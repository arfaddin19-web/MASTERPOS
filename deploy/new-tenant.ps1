<#
.SYNOPSIS
  Provisions a NEW CLIENT (tenant) on the cloud VPS — one company in the
  shared multi-tenant database — and verifies the new tenant can log in.

.DESCRIPTION
  One VPS hosts many clients: each gets its own Company (isolated by
  CompanyId, covered by the tenant tests) and logs into the SAME URL with
  their own ORG CODE. This script performs the two-step dance:
    1. logs in as an EXISTING admin (any tenant's — use a dedicated
       "platform" account for this, not a random client's admin, so the
       audit trail reads clearly),
    2. POSTs /api/onboarding (Admin-only, Cloud-only endpoint),
    3. round-trip-verifies by logging in as the NEW tenant's admin.

  No secrets live in this file: the performing admin's credentials and the
  new tenant's password are parameters.

.EXAMPLE
  .\deploy\new-tenant.ps1 -CompanyName "Kathmandu Cafe" -Slug kathmandu-cafe `
    -AdminUsername owner -AdminPassword 'Str0ng!Pass9' `
    -ByOrg vps-trial-traders -ByUsername vps-owner -ByPassword 'VpsOwner!2026'
#>
param(
    [Parameter(Mandatory)][string]$CompanyName,
    [Parameter(Mandatory)][string]$Slug,                # lowercase a-z0-9 and hyphens, unique, 1-50
    [Parameter(Mandatory)][string]$AdminUsername,
    [Parameter(Mandatory)][string]$AdminPassword,
    [string]$BusinessType = 'Cafe',                     # "Cafe" or "Trading"
    [string]$AdminFullName = '',
    [string]$AdminEmail = '',
    [string]$BaseUrl = 'https://163.47.151.148.sslip.io',
    [Parameter(Mandatory)][string]$ByOrg,               # existing tenant the operator belongs to
    [Parameter(Mandatory)][string]$ByUsername,
    [Parameter(Mandatory)][string]$ByPassword
)

$ErrorActionPreference = 'Stop'

function Invoke-Json([string]$Method, [string]$Path, $Body, $Headers = $null) {
    $p = @{ Uri = "$BaseUrl$Path"; Method = $Method; UseBasicParsing = $true
            ContentType = 'application/json; charset=utf-8'; TimeoutSec = 60 }
    if ($Headers) { $p.Headers = $Headers }
    if ($null -ne $Body) { $p.Body = ($Body | ConvertTo-Json -Depth 5) }
    return Invoke-WebRequest @p
}

# 1. operator login (an existing admin)
$op = (Invoke-Json Post '/api/auth/login' @{ org = $ByOrg; username = $ByUsername; password = $ByPassword }) | ConvertFrom-Json
$opH = @{ Authorization = "Bearer $($op.accessToken)" }
Write-Host "OK  operator logged in as $ByUsername ($ByOrg)"

# 2. provision the tenant
$fullName = if ($AdminFullName) { $AdminFullName } else { "$CompanyName Owner" }
$resp = Invoke-Json Post '/api/onboarding' @{
    CompanyName  = $CompanyName
    Slug         = $Slug
    BusinessType = $BusinessType
    AdminFullName = $fullName
    AdminUsername = $AdminUsername
    AdminPassword = $AdminPassword
    AdminEmail   = if ($AdminEmail) { $AdminEmail } else { $null }
} $opH
$new = $resp.Content | ConvertFrom-Json
Write-Host "OK  tenant created: slug=$($new.slug) company=$($new.companyId)"

# 3. round-trip: the new client's admin must get in with THEIR org code
$login = (Invoke-Json Post '/api/auth/login' @{ org = $new.slug; username = $AdminUsername; password = $AdminPassword }) | ConvertFrom-Json
if (-not $login.accessToken) { throw 'tenant login verification FAILED' }
if ($login.roleName -ne 'Admin') { throw "expected Admin role, got $($login.roleName)" }
Write-Host "OK  new tenant login verified (role=$($login.roleName))"

Write-Host ""
Write-Host "=== NEW CLIENT READY ===" -ForegroundColor Green
Write-Host "URL:      $BaseUrl"
Write-Host "Org code: $($new.slug)"
Write-Host "Username: $AdminUsername"
Write-Host "Password: $AdminPassword"
