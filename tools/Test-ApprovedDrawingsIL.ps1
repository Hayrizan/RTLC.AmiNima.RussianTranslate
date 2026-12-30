param([string]$Game='F:\Programms\Steam\steamapps\common\Am I Nima',[string]$Candidate)
$ErrorActionPreference='Stop'
$root=(Get-Location).Path
$folder=(Resolve-Path -LiteralPath $Candidate).Path
$managed=Join-Path $Game 'Am I Nima_Data\Managed';$core=Join-Path $Game 'BepInEx\core'
Add-Type -Path (Join-Path $core 'Mono.Cecil.dll')
$r=[Mono.Cecil.DefaultAssemblyResolver]::new()
$r.AddSearchDirectory($managed);$r.AddSearchDirectory($core);$r.AddSearchDirectory($folder)
$p=[Mono.Cecil.ReaderParameters]::new();$p.AssemblyResolver=$r
$m=[Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $folder 'RTLC.AmINima.RussianTranslation.dll'),$p)
$t=$m.GetType('RTLC.AmINima.RussianTranslation.ApprovedDrawings')
if(!$t -or $m.Assembly.Name.Version.ToString() -ne '2.1.10.0'){throw 'candidate metadata mismatch'}
$edges=@();$refs=@()
foreach ($method in $t.Methods){
 if(!$method.HasBody){continue}
 foreach($il in $method.Body.Instructions){
  $o=$il.Operand
  if($o -is [Mono.Cecil.MethodReference] -or $o -is [Mono.Cecil.FieldReference]){ if($null -eq $o.Resolve()){throw "missing member $o"};$refs+=$o.FullName}
 }
}
foreach($T2 in $m.Types){
 foreach($method in $T2.Methods){if(!$method.HasBody){continue};foreach($il in $method.Body.Instructions){
  $o=$il.Operand;if($o -is [Mono.Cecil.MethodReference] -and $o.DeclaringType.FullName -eq $t.FullName -and $T2.FullName -ne $t.FullName){$edges+="$($T2.Name).$($method.Name) -> $($o.Name)"}
 }}
}
$want=@('Plugin.Awake -> Initialize','Plugin.OnDestroy -> Shutdown','TextureBridge.GetReplacementTexture -> TryApply','TextureBridge.GetReplacementSprite -> TryApply','TextureBridge.Apply -> TryApply')
if((Compare-Object $want $edges)){throw "missing call edge in $edges"}
$expected=@{'RTLC.AmINima.RussianTranslation.approved-drawings.bc3'='11f61c923e619bc30ad122d8490fe64856fd532a91b6ee5d5fe2c591f091e5e3'; 'RTLC.AmINima.RussianTranslation.rtlc-video.bundle'='5f587b165d592b60ca9dcae9a60234cde5133f0c3bf6de77eab8d09cc5eaeb02'}
if ($m.Resources.Count -ne 2){throw 'unexpected resource count'}
foreach($res in $m.Resources){
 $str=$res.GetResourceStream();$hash=[Security.Cryptography.SHA256]::Create()
 try {$hex=[BitConverter]::ToString($hash.ComputeHash($str)).Replace('-','').ToLowerInvariant();if($hex -ne $expected[$res.Name]){throw "wrong resource $($res.Name)"};Write-Output "DLL resource $($res.Name) $($str.Length) $hex"} finally {$hash.Dispose();$str.Dispose()}
}
# Live DrawingTest renderer route: identify the stock method assigning the approved serialized Sprite array.
$gameassembly=[Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $managed 'Assembly-CSharp.dll'),$p)
$dt=$gameassembly.Types|Where-Object Name -eq 'DrawingTest'
if(!$dt){throw 'DrawingTest class missing'}
foreach($method in $dt.Methods){if(!$method.HasBody){continue};$calls=@($method.Body.Instructions|ForEach-Object {$_.Operand}|Where-Object {$_ -is [Mono.Cecil.MemberReference]}|ForEach-Object FullName)
 if($calls -match 'set_sprite|SetSprite'){Write-Output "Game $($method.FullName): $($calls -join '; ')"}}
Write-Output "PASS $(@($refs|Select-Object -Unique).Count) distinct member refs resolve on shipped libraries. Call edges: $($edges -join '; ')"
$m.Dispose();$gameassembly.Dispose();$r.Dispose()
