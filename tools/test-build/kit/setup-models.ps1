# Gets the full-size models ready for the RTS test build and writes models.pck beside rts.exe.
# Uses a folder of models you already downloaded from Google Drive (zips are fine), downloads any
# that are missing, then lets Godot prepare them. Nothing is installed; everything stays in here.
param([string]$Folder, [switch]$NoPrompt)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$here = $PSScriptRoot
$work = Join-Path $here 'models-work'
$win = $env:OS -eq 'Windows_NT'
$curl = if ($win) { 'curl.exe' } else { 'curl' }
$list = Get-Content (Join-Path $here 'models.json') -Raw | ConvertFrom-Json
if (-not $Folder -and -not $NoPrompt) {
  Write-Host "Already downloaded the models from Google Drive?"
  Write-Host "Drag that folder into this window and press Enter. Or just press Enter to download them all (about 4.6 GB)."
  $Folder = (Read-Host "Folder").Trim().Trim('"')
}
function Test-Glb($path) {
  if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $false }
  $s = [IO.File]::OpenRead($path)
  try { $b = New-Object byte[] 12; if ($s.Read($b, 0, 12) -lt 12) { return $false }
    return ([Text.Encoding]::ASCII.GetString($b, 0, 4) -eq 'glTF') -and ([BitConverter]::ToUInt32($b, 8) -eq $s.Length) }
  finally { $s.Dispose() }
}
New-Item -ItemType Directory -Force (Join-Path $work 'project/assets') | Out-Null

$have = @{}
if ($Folder) {
  if (-not (Test-Path -LiteralPath $Folder)) { throw "Folder not found: $Folder" }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $unzipped = Join-Path $work 'unzipped'
  foreach ($zip in Get-ChildItem -LiteralPath $Folder -Recurse -Filter *.zip) {
    Write-Host "Opening $($zip.Name)"
    $archive = [IO.Compression.ZipFile]::OpenRead($zip.FullName)
    try {
      foreach ($entry in $archive.Entries | Where-Object { $_.FullName -like '*.glb' }) {
        $out = [IO.Path]::GetFullPath((Join-Path $unzipped $entry.FullName))
        if (-not $out.StartsWith([IO.Path]::GetFullPath($unzipped))) { continue }
        if ((Test-Path -LiteralPath $out) -and (Get-Item -LiteralPath $out).Length -eq $entry.Length) { continue }
        New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $out, $true)
      }
    } finally { $archive.Dispose() }
  }
  foreach ($root in @($Folder, $unzipped)) {
    if (-not (Test-Path -LiteralPath $root)) { continue }
    foreach ($f in Get-ChildItem -LiteralPath $root -Recurse -Filter *.glb) {
      $have[$f.FullName.Replace('\', '/')] = $f.FullName
    }
  }
}

$n = 0; $got = 0; $failed = @()
foreach ($m in $list) {
  $n++
  $dir = Join-Path $work "project/assets/$($m.id)"
  $target = Join-Path $dir "$($m.id).glb"
  if ((Test-Path -LiteralPath $target) -and (Get-Item -LiteralPath $target).Length -eq $m.size -and (Test-Glb $target)) { $got++; continue }
  New-Item -ItemType Directory -Force $dir | Out-Null
  # the downloaded copy with the same folders at the end of its path and the same size
  $leaf = '/' + ($m.path -split '/')[-1]
  $local = $have.Keys | Where-Object { $_.EndsWith($leaf) -and (Get-Item -LiteralPath $have[$_]).Length -eq $m.size } | Select-Object -First 1
  if ($local) { Copy-Item -LiteralPath $have[$local] $target -Force }
  else {
    Write-Host "[$n/$($list.Count)] downloading $($m.id) ($([math]::Round($m.size / 1MB, 1)) MB)"
    foreach ($try in 1..3) {
      & $curl -sSL --fail -o $target "https://drive.usercontent.google.com/download?id=$($m.drive)&export=download&confirm=t"
      if (Test-Glb $target) { break }
      Start-Sleep 3
    }
  }
  if (Test-Glb $target) { $got++ } else { if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target }; $failed += $m.id }
}
Write-Host "$got of $($list.Count) models ready."

# Models that are not in Google Drive yet: anything in the "my models" folder (or the folder you gave)
# whose file name says which unit or building it is, such as "war factory 3d model.glb".
$known = @{}; foreach ($n in (Get-Content (Join-Path $here 'drive-files.json') -Raw | ConvertFrom-Json)) { $known[$n.ToLower()] = $true }
$mine = Join-Path $here 'my models'
$files = @()
foreach ($root in @($mine, $Folder)) {
  if ($root -and (Test-Path -LiteralPath $root)) {
    $files += Get-ChildItem -LiteralPath $root -Recurse -Filter *.glb | Where-Object { -not $known[$_.Name.ToLower()] }
  }
}
$used = @{}
foreach ($m in ((Get-Content (Join-Path $here 'missing.json') -Raw | ConvertFrom-Json) | Sort-Object { -$_.words.Length })) {
  $hit = $files | Where-Object { -not $used[$_.FullName] -and ((' ' + ($_.BaseName.ToLower() -replace '[^a-z0-9]+', ' ') + ' ').Contains(' ' + $m.words + ' ')) } |
    Sort-Object { $_.Name -notlike '*animated*' } | Select-Object -First 1
  if (-not $hit -or -not (Test-Glb $hit.FullName)) { continue }
  $used[$hit.FullName] = $true
  $dir = Join-Path $work "project/assets/$($m.id)"
  New-Item -ItemType Directory -Force $dir | Out-Null
  Copy-Item -LiteralPath $hit.FullName (Join-Path $dir "$($m.id).glb") -Force
  Write-Host "Added $($hit.Name) as $($m.id)"
}
foreach ($f in $files) { if (-not $used[$f.FullName] -and $f.FullName.StartsWith($mine)) { Write-Host "Not used, I can't tell what it is: $($f.Name)" } }
if ($failed) { Write-Host "Could not get: $($failed -join ', '). The game will use stand-ins for these. Run this again later to retry." }

$name = if ($win) { 'Godot_v4.7.2-stable_win64.exe' } else { 'Godot_v4.7.2-stable_linux.x86_64' }
$godot = Join-Path $work $name
if (-not (Test-Path -LiteralPath $godot)) {
  Write-Host 'Downloading Godot (used only to prepare the models)'
  $base = 'https://github.com/godotengine/godot/releases/download/4.7.2-stable'
  & $curl -sSL --fail -o "$work/godot.zip" "$base/$name.zip"
  & $curl -sSL --fail -o "$work/sums.txt" "$base/SHA512-SUMS.txt"
  $want = (Get-Content "$work/sums.txt" | Where-Object { $_ -match ([regex]::Escape("$name.zip") + '$') }) -split '\s+' | Select-Object -First 1
  if ((Get-FileHash "$work/godot.zip" -Algorithm SHA512).Hash -ne $want) { throw 'The Godot download is damaged. Run this again.' }
  Expand-Archive "$work/godot.zip" $work -Force
  if (-not $win) { chmod +x $godot }
}
Copy-Item (Join-Path $here 'pack-project/*') (Join-Path $work 'project') -Force

Write-Host 'Preparing the models. This takes a while the first time (likely 10 minutes or more). Leave this window open.'
$project = Join-Path $work 'project'
$pack = Join-Path $here 'models.pck'
function Invoke-Godot([string[]]$a, [string]$log) {
  $p = Start-Process -FilePath $godot -ArgumentList $a -PassThru -NoNewWindow -RedirectStandardOutput "$work/$log.txt" -RedirectStandardError "$work/$log-errors.txt"
  $null = $p.Handle
  $p.WaitForExit()
  if ($p.ExitCode -ne 0) { throw "Godot stopped early (code $($p.ExitCode)). Please send me models-work/$log.txt and models-work/$log-errors.txt." }
}
$quoted = '"' + $project + '"'
Invoke-Godot @('--headless', '--path', $quoted, '--import') 'import'
Write-Host 'Packing'
$tmp = Join-Path $work 'new.pck'
Invoke-Godot @('--headless', '--path', $quoted, '--export-pack', 'Windows', ('"' + $tmp + '"')) 'pack'
if (-not (Test-Path -LiteralPath $tmp)) { throw 'Godot made no pack. Please send me the text files in models-work.' }
Move-Item -LiteralPath $tmp $pack -Force
Write-Host "Done: models.pck, $([math]::Round((Get-Item -LiteralPath $pack).Length / 1GB, 2)) GB. You can now open 'Look at the models' or 'Play'."
