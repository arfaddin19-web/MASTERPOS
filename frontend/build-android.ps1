<#
  build-android.ps1 -- builds the staff app (step 2, docs/PARITY-PLAN.md D6/D8).

  One command, four stages, because they must happen in this order and each
  one has a trap of its own:

    1. guard      scan every android/ res XML for "--" inside a comment.
                  AAPT2 rejects it and reports the LINE but not the cause, so
                  it reads like a corrupt file. (It cost three build attempts.)
    2. web build  `npx vite build`, NOT `npm run build`: the tsc -b baseline
                  still fails on BankReconciliationTab / LedgerAccountBrowser /
                  PartyReconciliationTab / AdvancesTab / EmployeesTab, which is
                  exactly why CI and installer/publish.ps1 use vite too.
    3. cap sync   copies dist/ + capacitor.config into android/. Skipping this
                  ships the PREVIOUS web build inside the APK -- silent, and
                  the symptom is "my new frontend feature isn't in the app".
    4. gradle     assembleDebug (installable APK) or bundleRelease (the
                  signed .aab Play wants).

  Prerequisites (docs/MOBILE-APP.md "Build prerequisites"):
    - JDK 21. Capacitor 9 compiles with source/release 21; a JDK 17 build
      dies with "invalid source release: 21". Defaults to the copy this repo
      keeps in .tools/ (gitignored) -- pass -JavaHome for another one.
    - Android SDK with platform 37 + build-tools 36.
    - for -Mode release: frontend/android/key.properties, written from the
      keystore in C:\MASTERPOS-keys\android (never committed).
#>
[CmdletBinding()]
param(
    [ValidateSet('debug', 'release')]
    [string]$Mode = 'debug',

    [string]$VersionName = '1.0.0',

    # Empty => date-based (yyMMddHH). Play needs a STRICTLY increasing
    # versionCode; deriving it means nobody has to remember to bump one.
    [string]$VersionCode = '',

    [string]$JavaHome = 'C:\MASTERPOS\.tools\jdk-21.0.13.1+2',

    [string]$AndroidSdk = "$env:LOCALAPPDATA\Android\Sdk"
)

$ErrorActionPreference = 'Stop'
$feDir      = $PSScriptRoot                      # .../MASTERPOS/frontend
$repoRoot   = Split-Path $PSScriptRoot -Parent   # .../MASTERPOS
$androidDir = Join-Path $feDir 'android'
$resDir     = Join-Path $androidDir 'app\src\main\res'

function Step([string]$m) { Write-Output "==> $m" }
function Die([string]$m) { Write-Output "FAILED: $m"; exit 1 }

# --- 0. toolchain --------------------------------------------------------
if (-not (Test-Path (Join-Path $JavaHome 'bin\javac.exe'))) { Die "JDK 21 not found at $JavaHome (Capacitor 9 needs release 21). See docs/MOBILE-APP.md." }
if (-not (Test-Path (Join-Path $AndroidSdk 'platform-tools'))) { Die "Android SDK not found at $AndroidSdk." }

$env:JAVA_HOME = $JavaHome
$env:ANDROID_HOME = $AndroidSdk
$env:ANDROID_SDK_ROOT = $AndroidSdk
# Gradle resolves the SDK from JAVA_HOME's sibling only if ANDROID_HOME is
# unset on some setups; set both explicitly rather than guess.

# --- 1. XML comment guard ------------------------------------------------
Step "checking res/ XML comments for a double hyphen"
$bad = @()
foreach ($f in (Get-ChildItem $resDir -Recurse -Filter *.xml -ErrorAction SilentlyContinue)) {
    $text = Get-Content $f.FullName -Raw -ErrorAction SilentlyContinue
    if (-not $text) { continue }
    foreach ($m in [regex]::Matches($text, '<!--(.*?)-->', 'Singleline')) {
        if ($m.Groups[1].Value.Contains('--')) { $bad += $f.FullName; break }
    }
}
if ($bad.Count -gt 0) {
    $bad | ForEach-Object { Write-Output "  $_" }
    Die "an XML comment contains '--' (AAPT2 rejects it; the error names the line, not the cause)."
}
Write-Output "    clean"

# --- 2. web build --------------------------------------------------------
Step "building the web app (vite)"
Push-Location $feDir
try {
    & npx vite build
    if ($LASTEXITCODE -ne 0) { Die "vite build failed." }
}
finally { Pop-Location }

# --- 3. sync into the native project ------------------------------------
Step "syncing web assets + config into android/"
Push-Location $feDir
try {
    & npx cap sync android
    if ($LASTEXITCODE -ne 0) { Die "cap sync failed." }
}
finally { Pop-Location }

# --- 4. gradle -----------------------------------------------------------
if (-not $VersionCode) { $VersionCode = Get-Date -Format 'yyMMddHH' }
if ([int64]$VersionCode -gt 2100000000) { Die "versionCode $VersionCode exceeds Android's 2100000000 limit." }

$gradleTask = if ($Mode -eq 'release') { 'bundleRelease' } else { 'assembleDebug' }
if ($Mode -eq 'release' -and -not (Test-Path (Join-Path $androidDir 'key.properties'))) {
    Die "release needs frontend/android/key.properties. Generate it from C:\MASTERPOS-keys\android\keystore.properties (docs/MOBILE-APP.md)."
}

Step "gradle $gradleTask (versionCode=$VersionCode versionName=$VersionName)"
Push-Location $androidDir
try {
    & .\gradlew.bat $gradleTask --no-daemon "-PversionCode=$VersionCode" "-PversionName=$VersionName"
    if ($LASTEXITCODE -ne 0) { Die "gradle $gradleTask failed." }
}
finally { Pop-Location }

# --- 5. report -----------------------------------------------------------
$artifact = if ($Mode -eq 'release') {
    Get-ChildItem (Join-Path $androidDir 'app\build\outputs\bundle\release\*.aab') -ErrorAction SilentlyContinue | Select-Object -First 1
} else {
    Get-ChildItem (Join-Path $androidDir 'app\build\outputs\apk\debug\*.apk') -ErrorAction SilentlyContinue | Select-Object -First 1
}

if (-not $artifact) { Die "gradle succeeded but no artifact was found." }

Write-Output ""
Write-Output "BUILD OK  mode=$Mode  versionCode=$VersionCode  versionName=$VersionName"
Write-Output "  $($artifact.FullName)"
Write-Output ("  {0:N2} MB  {1}" -f ($artifact.Length / 1MB), $artifact.LastWriteTime)
if ($Mode -eq 'release') {
    Write-Output "  next: upload to Play Console (docs/MOBILE-APP.md, submission checklist)"
} else {
    Write-Output "  next: adb install -r `"$($artifact.FullName)`""
}
exit 0
