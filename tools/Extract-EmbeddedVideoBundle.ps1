param([Parameter(Mandatory=$true)][string]$Dll,[Parameter(Mandatory=$true)][string]$Out)
$ErrorActionPreference = 'Stop'
$src = (Resolve-Path -LiteralPath $Dll).Path
if ((Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash -ne '0035EC9C3BB633314BCFFEC2D4856C85AF420FEBC0F6D2541090FAAA7E1D0CDC') { throw 'Expected verified 2.1.13 release DLL' }
$target = [System.IO.Path]::GetFullPath($Out)
if (Test-Path -LiteralPath $target) { throw 'Output already exists; choose a fresh path' }
$parent = [System.IO.Path]::GetDirectoryName($target)
if (-not (Test-Path -LiteralPath $parent -PathType Container)) { throw 'Create the output directory first' }
$a = [System.Reflection.Assembly]::LoadFile($src)
$s = $a.GetManifestResourceStream('RTLC.AmINima.RussianTranslation.rtlc-video.bundle')
if ($null -eq $s) { throw 'Embedded bundle not found' }
$m = [System.IO.MemoryStream]::new()
try { $s.CopyTo($m); $bytes = $m.ToArray() } finally { $s.Dispose(); $m.Dispose() }
$h = [System.Security.Cryptography.SHA256]::Create()
try { $digest = [BitConverter]::ToString($h.ComputeHash($bytes)).Replace('-','') } finally { $h.Dispose() }
if ($digest -ne '5F587B165D592B60CA9DCAE9A60234CDE5133F0C3BF6DE77EAB8D09CC5EAEB02') { throw 'Unexpected resource SHA-256' }
[System.IO.File]::WriteAllBytes($target,$bytes)
Write-Output "$digest  $target"
