# MasterPOS .docx generator - pure .NET OOXML (no Word COM, no hang)
# Reads the marker .txt files and writes real .docx packages via ZipArchive.

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$SrcDir = 'C:\MASTERPOS\docs-src'
$OutDir = 'D:\IMS\SNMC IRD\IMS DOCUMENTS'

if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }

$jobs = @(
  @{ Src = 'UserManual.txt';        Doc = 'MasterPOS User Manual.docx';    Title = 'MasterPOS User Manual' },
  @{ Src = 'SystemArchitecture.txt'; Doc = 'MasterPOS System Architecture.docx'; Title = 'MasterPOS System Architecture' }
)

function Xml-Escape([string]$s) {
  if ($s -eq $null) { return '' }
  return $s.Replace('&','&amp;').Replace('<','&lt;').Replace('>','&gt;').Replace('"','&quot;').Replace("'",'&apos;')
}

function Parse-File([string]$path) {
  $elems = New-Object System.Collections.Generic.List[object]
  foreach ($raw in Get-Content -LiteralPath $path) {
    $line = [string]$raw
    $kind = 'P'

    if ($line -match '^(={1,3})\s') {
      $level = $Matches[1].Length
      $kind = if ($level -ge 3) { 'H1' } else { 'H2' }
      $line = $line.Substring($Matches[1].Length).TrimStart()
    }
    elseif ($line -match '^(#{1,3})\s') {
      $level = $Matches[1].Length
      $kind = if ($level -eq 3) { 'H2' } elseif ($level -eq 2) { 'H2' } else { 'H1' }
      $line = $line.Substring($Matches[1].Length).TrimStart()
    }
    elseif ($line -match '^([PBN]):\s?') {
      $kind = $Matches[1]
      $line = $line.Substring($Matches[1].Length + 1).TrimStart()
    }

    if ($line.Trim().Length -eq 0) { continue }
    $elems.Add([pscustomobject]@{ Kind = $kind; Text = $line.Trim() })
  }
  return ,$elems
}

# ---------------------------------------------------------------- OOXML parts
$contentTypesXml = @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/><Override PartName="/word/numbering.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml"/><Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/><Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/></Types>
'@
$relsXml = @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/><Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties" Target="docProps/app.xml"/></Relationships>
'@
$docRelsXml = @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering" Target="numbering.xml"/></Relationships>
'@
$stylesXml = @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="Calibri" w:hAnsi="Calibri" w:cs="Calibri"/><w:sz w:val="22"/><w:szCs w:val="22"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after="120" w:line="276" w:lineRule="auto"/></w:pPr></w:pPrDefault></w:docDefaults><w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/><w:qFormat/></w:style><w:style w:type="paragraph" w:styleId="Title"><w:name w:val="Title"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:qFormat/><w:rPr><w:rFonts w:ascii="Calibri Light" w:hAnsi="Calibri Light"/><w:b/><w:color w:val="1F3864"/><w:sz w:val="36"/><w:szCs w:val="36"/></w:rPr><w:pPr><w:spacing w:after="240"/></w:pPr></w:style><w:style w:type="paragraph" w:styleId="Heading1"><w:name w:val="heading 1"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:qFormat/><w:keepNext/><w:keepLines/><w:outlineLvl w:val="0"/><w:rPr><w:b/><w:color w:val="1F3864"/><w:sz w:val="32"/><w:szCs w:val="32"/></w:rPr><w:pPr><w:spacing w:before="240" w:after="120"/></w:pPr></w:style><w:style w:type="paragraph" w:styleId="Heading2"><w:name w:val="heading 2"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:qFormat/><w:keepNext/><w:keepLines/><w:outlineLvl w:val="1"/><w:rPr><w:b/><w:color w:val="2E5395"/><w:sz w:val="28"/><w:szCs w:val="28"/></w:rPr><w:pPr><w:spacing w:before="200" w:after="100"/></w:pPr></w:style><w:style w:type="paragraph" w:styleId="ListBullet"><w:name w:val="List Bullet"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:qFormat/><w:numPr><w:numId w:val="1"/></w:numPr><w:rPr><w:sz w:val="22"/><w:szCs w:val="22"/></w:rPr><w:pPr><w:ind w:left="360"/></w:pPr></w:style><w:style w:type="paragraph" w:styleId="ListNumber"><w:name w:val="List Number"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:qFormat/><w:numPr><w:numId w:val="2"/></w:numPr><w:pPr><w:ind w:left="360"/></w:pPr></w:style></w:styles>
'@
$numberingXml = @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:numbering xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:abstractNum w:abstractNumId="0"><w:multiLevelType w:val="singleLevel"/><w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="bullet"/><w:lvlText w:val="&#9679;"/><w:lvlJc w:val="left"/><w:pPr><w:ind w:left="360" w:hanging="360"/></w:pPr><w:rPr><w:color w:val="1F3864"/><w:sz w:val="20"/></w:rPr></w:lvl></w:abstractNum><w:abstractNum w:abstractNumId="1"><w:multiLevelType w:val="singleLevel"/><w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%1."/><w:lvlJc w:val="left"/><w:pPr><w:ind w:left="360" w:hanging="360"/></w:pPr></w:lvl></w:abstractNum><w:num w:numId="1"><w:abstractNumId w:val="0"/></w:num><w:num w:numId="2"><w:abstractNumId w:val="1"/></w:num></w:numbering>
'@

function New-CoreProps([string]$title, [string]$desc) {
  return @"
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:dcmitype="http://purl.org/dc/dcmitype/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><dc:title>$(Xml-Escape $title)</dc:title><dc:subject>MasterPOS documentation</dc:subject><dc:creator>MasterPOS</dc:creator><dc:description>$(Xml-Escape $desc)</dc:description><dcterms:created xsi:type="dcterms:W3CDTF">$(Get-Date -Format "yyyy-MM-ddTHH:mm:ssZ")</dcterms:created></cp:coreProperties>
"@
}
function New-AppProps() {
  return '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties" xmlns:vt="http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes"><Application>MasterPOS</Application><Company>MasterPOS</Company></Properties>'
}

function Build-DocumentXml([System.Collections.Generic.List[object]]$elems) {
  $sb = New-Object System.Text.StringBuilder
  [void]$sb.Append('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>')
  [void]$sb.Append('<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>')
  foreach ($e in $elems) {
    $txt = Xml-Escape $e.Text
    switch ($e.Kind) {
      'H1' { $ps = 'Heading1' }
      'H2' { $ps = 'Heading2' }
      'B'  { $ps = 'ListBullet' }
      'N'  { $ps = 'ListNumber' }
      default { $ps = $null }
    }
    if ($ps) {
      [void]$sb.Append('<w:p><w:pPr><w:pStyle w:val="')
      [void]$sb.Append($ps)
      [void]$sb.Append('"/></w:pPr><w:r><w:t xml:space="preserve">')
      [void]$sb.Append($txt)
      [void]$sb.Append('</w:t></w:r></w:p>')
    }
    else {
      [void]$sb.Append('<w:p><w:r><w:t xml:space="preserve">')
      [void]$sb.Append($txt)
      [void]$sb.Append('</w:t></w:r></w:p>')
    }
  }
  [void]$sb.Append('<w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1134" w:right="1134" w:bottom="1134" w:left="1134" w:header="720" w:footer="720" w:gutter="0"/></w:sectPr></w:body></w:document>')
  return $sb.ToString()
}

function Write-Docx([string]$outPath, [System.Collections.Generic.List[object]]$elems, [string]$title, [string]$desc) {
  if (Test-Path -LiteralPath $outPath) { Remove-Item -LiteralPath $outPath -Force }
  $zip = [System.IO.Compression.ZipFile]::Open($outPath, [System.IO.Compression.ZipArchiveMode]::Create)
  try {
    $parts = [ordered]@{
      '[Content_Types].xml'                = $contentTypesXml
      '_rels/.rels'                        = $relsXml
      'word/_rels/document.xml.rels'       = $docRelsXml
      'word/styles.xml'                    = $stylesXml
      'word/numbering.xml'                 = $numberingXml
      'word/document.xml'                  = (Build-DocumentXml $elems)
      'docProps/core.xml'                  = (New-CoreProps $title $desc)
      'docProps/app.xml'                   = (New-AppProps)
    }
    foreach ($name in $parts.Keys) {
      $entry = $zip.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
      $sw = New-Object System.IO.StreamWriter($entry.Open(), (New-Object System.Text.UTF8Encoding($false)))
      $sw.Write($parts[$name]); $sw.Close()
    }
  }
  finally { $zip.Dispose() }
}

foreach ($job in $jobs) {
  $srcPath = Join-Path $SrcDir $job.Src
  $elems = Parse-File $srcPath
  $outPath = Join-Path $OutDir $job.Doc
  Write-Docx $outPath $elems $job.Title $job.Title
  $kinds = $elems | Group-Object Kind | ForEach-Object { "$($_.Name)=$($_.Count)" }
  Write-Output ("OK  {0}  ->  {1}  [{2}]" -f $job.Src, $outPath, ($kinds -join ' '))
}
Write-Output 'DONE'
