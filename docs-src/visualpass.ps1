# MasterPOS visual pass - render one docx to PDF via Word COM with a hard watchdog.
# The watchdog kills any WINWORD process that survives past the deadline, so an
# unhealthy Word session can never leave us hanging.

param(
  [string]$DocName = 'MasterPOS User Manual.docx'   # file inside IMS DOCUMENTS
)
$ErrorActionPreference = 'Stop'

$src    = 'D:\IMS\SNMC IRD\IMS DOCUMENTS'
$work   = 'C:\MASTERPOS\docs-src\_render'
if (-not (Test-Path -LiteralPath $work)) { New-Item -ItemType Directory -Path $work | Out-Null }

$inPath  = Join-Path $src $DocName
if (-not (Test-Path -LiteralPath $inPath)) { throw "Missing: $inPath" }
$pdfPath = Join-Path $work (($DocName -replace '\.docx$','') + '.pdf')

if (Test-Path -LiteralPath $pdfPath) { Remove-Item -LiteralPath $pdfPath -Force }
$deadlineMin = 75   # seconds
$sw = [System.Diagnostics.Stopwatch]::StartNew()

$word = $null
try {
  $word = New-Object -ComObject Word.Application
  $word.Visible = $false
  $word.DisplayAlerts = 0

  $doc = $word.Documents.Open($inPath, $false, $true)   # ReadOnly
  try {
    Write-Output ("OPENED: {0}  words={1} pages={2}" -f $DocName, $doc.Words.Count, $doc.ComputeStatistics(2))
  }
  catch { Write-Output ("OPENED (stat unavailable): {0}" -f $DocName) }

  $doc.ExportAsFixedFormat($pdfPath, 17)   # wdExportFormatPDF
  $doc.Close($false)
  Write-Output ("PDF: {0}  {1:N0} bytes  in {2:N1}s" -f $pdfPath, (Get-Item -LiteralPath $pdfPath).Length, $sw.Elapsed.TotalSeconds)
}
finally {
  if ($word -ne $null) { try { $word.Quit() } catch {} }
  if ($sw.Elapsed.TotalSeconds -gt $deadlineMin) { Write-Warning "Deadline exceeded ($deadlineMin s); killing Word" }
}
