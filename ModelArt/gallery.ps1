param([string]$Before, [string]$After, [string]$Output)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$base=[Drawing.ColorTranslator]::FromHtml('#15171b')
$ink=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#eeefed'))
$accent=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#ff9054'))
$font=[Drawing.Font]::new('Segoe UI',20,[Drawing.FontStyle]::Bold)
$big=[Drawing.Font]::new('Segoe UI',29,[Drawing.FontStyle]::Bold)
New-Item $Output -ItemType Directory -Force | Out-Null
$names=[ordered]@{hk416='HK416';akm='AKM';rpk74='RPK-74';vityaz='PP-19 Vityaz';aks74u='AKS-74U';asval='AS Val';vss='VSS';mp5sd='MP5SD';m82='Barrett M82A1';m110='M110 SASS';pkp='PKP';m249='M249';scarh='SCAR-H';m4a1='M4A1';ak12='AK-12';x95='X95';vector='Vector';p90='P90';mp7='MP7';saiga12='Saiga-12';ks23='KS-23';dvl10='DVL-10';awm='AWM';g19='G19';deagle='Desert Eagle';aps='APS'}
$keys=@($names.Keys)
for($start=0;$start -lt $keys.Count;$start+=4){
 $rows=[Math]::Min(4,$keys.Count-$start);$sheet=[Drawing.Bitmap]::new(2544,(130+$rows*439));$g=[Drawing.Graphics]::FromImage($sheet)
 try{
  $g.Clear($base);$g.DrawString('DUMMYWAR     /     '+(('{0:00}' -f (1+$start/4))),$big,$ink,32,23)
  $g.DrawString('BEFORE     /     3-QUARTER',$font,$accent,36,87);$g.DrawString('AFTER     /     3-QUARTER',$font,$accent,1284,87)
  for($i=0;$i -lt $rows;$i++){
   $key=$keys[$start+$i];$y=135+$i*439
   $g.DrawString($names[$key],$font,$ink,36,$y)
   for($j=0;$j -lt 2;$j++){
    $dir=@($Before,$After)[$j];$file=Get-ChildItem $dir -Filter "all_*_${key}_f34.png" | Select-Object -First 1
    $bmp=[Drawing.Bitmap]::FromFile($file.FullName)
    try{
     if($bmp.Width -ne 1280 -or $bmp.Height -ne 720){throw "unexpected capture size: $key"}
     $dst=[Drawing.Rectangle]::new((36+1248*$j),($y+42),1224,370)
     $src=[Drawing.Rectangle]::new(34,180,1224,370)
     $g.DrawImage($bmp,$dst,$src,[Drawing.GraphicsUnit]::Pixel)
    }finally{$bmp.Dispose()}
   }
  }
  $sheet.Save((Join-Path $Output ('Comparison_{0:00}.png' -f (1+$start/4))),[Drawing.Imaging.ImageFormat]::Png)
 }finally{$g.Dispose();$sheet.Dispose()}
}
$font.Dispose();$big.Dispose();$ink.Dispose();$accent.Dispose()
