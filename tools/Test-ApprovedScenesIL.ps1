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
$t=$m.GetType('RTLC.AmINima.RussianTranslation.ApprovedScenes')
if(!$t -or $m.Assembly.Name.Version.ToString() -ne '2.1.12.0'){throw 'candidate metadata mismatch'}
$edges=@();$refs=@()
foreach ($type in @($t)+@($t.NestedTypes)){
 foreach ($method in $type.Methods){
  if(!$method.HasBody){continue}
  foreach($il in $method.Body.Instructions){
   $o=$il.Operand
   if($o -is [Mono.Cecil.MethodReference] -or $o -is [Mono.Cecil.FieldReference]){ if($null -eq $o.Resolve()){throw "missing member $o"};$refs+=$o.FullName}
  }
 }
}
foreach($T2 in $m.Types){
 foreach($method in $T2.Methods){if(!$method.HasBody){continue};foreach($il in $method.Body.Instructions){
  $o=$il.Operand;if($o -is [Mono.Cecil.MethodReference] -and $o.DeclaringType.FullName -eq $t.FullName -and $T2.FullName -ne $t.FullName){$edges+="$($T2.Name).$($method.Name) -> $($o.Name)"}
 }}
}
$want=@('Plugin.Awake -> Initialize','Plugin.OnDestroy -> Shutdown','Plugin.Update -> Pump','Plugin.OnSceneLoaded -> RefreshLoaded','Plugin.BeforeLocalizationAddressableCallback -> RefreshLoaded','Plugin.PatchApprovedEndingsAddressables -> SetHookActive','TextureBridge.GetReplacementTexture -> TryApply','TextureBridge.GetReplacementSprite -> TryApply','TextureBridge.Apply -> TryApply')
if((Compare-Object $want $edges)){throw "missing call edge in $edges"}
$expected=@{'RTLC.AmINima.RussianTranslation.approved-scenes.raw'='3e9396962297a5738fc5d754e0f805bf0ef5d46702da8ab7c5eaff93cda33003';'RTLC.AmINima.RussianTranslation.approved-drawings.bc3'='11f61c923e619bc30ad122d8490fe64856fd532a91b6ee5d5fe2c591f091e5e3'; 'RTLC.AmINima.RussianTranslation.rtlc-video.bundle'='5f587b165d592b60ca9dcae9a60234cde5133f0c3bf6de77eab8d09cc5eaeb02';'RTLC.AmINima.RussianTranslation.cask.frame1.png'='a6d76d12afedb186412c1864bc7033dfc21471c18ea89ab3b92c1f67a8bcc5d3';'RTLC.AmINima.RussianTranslation.cask.frame2.png'='d779977100f34beee8cdbcb4653181f035c243cd1d76e8e4fd375cebfea2fb27';'RTLC.AmINima.RussianTranslation.cask.frame3.png'='ea007f91a81f7629c7980d295acf3dbbb873d7928b7d66ec431971a9ee64f7c4'}
if ($m.Resources.Count -ne 6){throw 'unexpected resource count'}
foreach($res in $m.Resources){
 $str=$res.GetResourceStream();$hash=[Security.Cryptography.SHA256]::Create()
 try {$hex=[BitConverter]::ToString($hash.ComputeHash($str)).Replace('-','').ToLowerInvariant();if($hex -ne $expected[$res.Name]){throw "wrong resource $($res.Name)"};Write-Output "DLL resource $($res.Name) $($str.Length) $hex"} finally {$hash.Dispose();$str.Dispose()}
}
# Verify both exact known metadata types are used in Harmony dispatch, not an arbitrary scene guess.
$plugin=$m.GetType('RTLC.AmINima.RussianTranslation.Plugin')
$method=@($plugin.Methods|Where-Object Name -eq 'PatchApprovedEndingsAddressables')[0]
$strs=$method.Body.Instructions|? OpCode -eq ([Mono.Cecil.Cil.OpCodes]::Ldstr)|% Operand
foreach($name in ('AddressableContentLoader','AddressableAssetRoot','InvokeSafely','BeforeLocalizationAddressableCallback')){if($strs -notcontains $name){throw "Missing addressable dispatch $name"}}
$gameassembly=[Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $managed 'Assembly-CSharp.dll'),$p)
$loader=@($gameassembly.Types|Where-Object Name -eq 'AddressableContentLoader')[0]
$routes=@($loader.Methods|Where-Object Name -eq 'InvokeSafely'|ForEach-Object FullName)
if(($routes -join '; ') -notmatch 'System.Action.*AddressableAssetRoot'){throw 'actual dispatched method missing'}
Write-Output "PASS actual Addressables handler discovered: $($routes -join '; ')"
Write-Output "PASS $(@($refs|Select-Object -Unique).Count) distinct member refs resolve on shipped libraries. Call edges: $($edges -join '; ')"
$m.Dispose();$gameassembly.Dispose();$r.Dispose()
