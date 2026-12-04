# MasterPOS docs builder - runs Word COM to render .txt sources into .docx

param(
  [string]$SrcDir  = 'C:\MASTERPOS\docs-src',
  [string]$OutDir  = 'D:\IMS\SNMC IRD\IMS DOCUMENTS'
)

$ErrorActionPreference = 'Stop'

$jobs = @(
  @{ Src = 'UserManual.txt';        Doc = 'MasterPOS User Manual.docx' },
  @{ Src = 'SystemArchitecture.txt'; Doc = 'MasterPOS System Architecture.docx' }
)

$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0

try {
  foreach ($job in $jobs) {
    $srcPath = Join-Path $SrcDir $job.Src
    $outPath = Join-Path $OutDir $job.Doc

    if (-not (Test-Path -LiteralPath $srcPath)) { throw "Missing source: $srcPath" }

    $doc = $word.Documents.Add()
    $sel = $word.Selection
    $sel.Style = $doc.Styles.Item('Normal')

    $inBullets = $false
    $lineNo = 0
    foreach ($raw in Get-Content -LiteralPath $srcPath) {
      $lineNo++
      $line = $raw

      $h1 = $false; $h2 = $false; $h3 = $false
      if ($line -like '=*') {
        $t = $line.TrimStart('=')
        if ($t -ne $line) {
          $c = $line.Length - $t.Length
          if ($c -ge 3) { $h3 = $true }
          elseif ($c -eq 2) { $h2 = $true }
          else { $h1 = $true }
          $line = $t.TrimStart(' ')
        }
      }
      elseif ($line -like '#*') {
        $t = $line.TrimStart('#')
        if ($t -ne $line) {
          $c = $line.Length - $t.Length
          if ($c -eq 3) { $h3 = $true }
          elseif ($c -eq 2) { $h2 = $true }
          else { $h1 = $true }
          $line = $t.TrimStart(' ')
        }
      }

      $isBullet = $false
      $isNum = $false
      if (-not $h1 -and -not $h2 -and -not $h3) {
        if ($line -like 'B:*') { $isBullet = $true; $line = $line.Substring(2).TrimStart(' ') }
        elseif ($line -like 'N:*') { $isNum = $true;    $line = $line.Substring(2).TrimStart(' ') }
        elseif ($line -like 'P:*') { $line = $line.Substring(2).TrimStart(' ') }
      }

      $line = $line.TrimStart(' ')

      if ($line.Length -eq 0 -and -not $isBullet) { continue }

      if ($h1) { $sel.Style = $doc.Styles.Item('Heading 1') }
      elseif ($h2) { $sel.Style = $doc.Styles.Item('Heading 2') }
      elseif ($h3) { $sel.Style = $doc.Styles.Item('Heading 3') }
      elseif ($isBullet) { $sel.Style = $doc.Styles.Item('List Bullet') }
      elseif ($isNum) { $sel.Style = $doc.Styles.Item('List Number') }
      else { $sel.Style = $doc.Styles.Item('Normal') }

      $sel.TypeText($line)

      if (($line.Length -eq 0) -and ($sel.Style.NameLocal -like 'List*')) {
        # empty list tail: no-op
      }

      $sel.TypeParagraph()

      # reset style after every line so the next line picks its own
      $sel.Style = $doc.Styles.Item('Normal')
    }

    $doc.SaveAs2($outPath, 16)  # wdFormatDocumentDefault = 16 (.docx)
    Write-Output ("OK  {0}  ({1} lines)" -f $job.Doc, $lineNo)
    $doc.Close([ref]0)
  }
}
finally {
  $word.Quit()
  [System.Runtime.InteropServices.Marshal]::ReleaseComObject($word) | Out-Null
}
