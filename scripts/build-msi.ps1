#Requires -Version 5.1
param(
    [string]$Version = "0.1.0",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
Set-Location $root

Write-Host "==> Building UI" -ForegroundColor Cyan
Push-Location (Join-Path $root "client")
npm install
npm run build
Pop-Location

Write-Host "==> Publishing API" -ForegroundColor Cyan
$publishDir = Join-Path $root "artifacts\publish"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish (Join-Path $root "src\IpmiFanControl.Api\IpmiFanControl.Api.csproj") `
    -c $Configuration `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -o $publishDir

Write-Host "==> Ensuring WiX 5.x" -ForegroundColor Cyan
$env:PATH = "$env:USERPROFILE\.dotnet\tools;$env:PATH"
$wixVer = $null
try { $wixVer = (& wix --version 2>$null) } catch { }
if (-not $wixVer -or $wixVer -notmatch '^5\.') {
    dotnet tool uninstall -g wix 2>$null | Out-Null
    dotnet tool install -g wix --version 5.0.2
    $env:PATH = "$env:USERPROFILE\.dotnet\tools;$env:PATH"
}

$wixDir = Join-Path $root "installer"
New-Item -ItemType Directory -Force -Path $wixDir | Out-Null
$wxs = Join-Path $wixDir "Product.wxs"

@"
<?xml version="1.0" encoding="UTF-8"?>
<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">
  <Package Name="IPMI Fan Control" Manufacturer="IPMI Fan Control" Version="$Version" UpgradeCode="B6E3C2A1-4D5F-6789-ABCD-EF0123456789" Scope="perMachine">
    <MajorUpgrade DowngradeErrorMessage="A newer version is already installed." />
    <MediaTemplate EmbedCab="yes" />
    <Feature Id="Main" Title="IPMI Fan Control" Level="1">
      <ComponentGroupRef Id="ProductComponents" />
      <ComponentRef Id="ApplicationShortcut" />
    </Feature>
    <StandardDirectory Id="ProgramFiles64Folder">
      <Directory Id="INSTALLFOLDER" Name="IPMI Fan Control">
        <Component Id="ApplicationShortcut" Guid="A1B2C3D4-E5F6-7890-ABCD-EF1234567890">
          <Shortcut Id="StartMenuShortcut" Name="IPMI Fan Control" Description="Dell IPMI / iDRAC fan control dashboard" Target="[INSTALLFOLDER]IpmiFanControl.Api.exe" WorkingDirectory="INSTALLFOLDER" />
          <RegistryValue Root="HKCU" Key="Software\IpmiFanControl" Name="installed" Type="integer" Value="1" KeyPath="yes" />
        </Component>
      </Directory>
    </StandardDirectory>
  </Package>
</Wix>
"@ | Set-Content -Path $wxs -Encoding UTF8

Write-Host "==> Generating file components" -ForegroundColor Cyan
$filesWxs = Join-Path $wixDir "Files.wxs"
$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('<?xml version="1.0" encoding="UTF-8"?>')
[void]$sb.AppendLine('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">')
[void]$sb.AppendLine('  <Fragment>')
[void]$sb.AppendLine('    <ComponentGroup Id="ProductComponents" Directory="INSTALLFOLDER">')

$index = 0
Get-ChildItem $publishDir -Recurse -File | ForEach-Object {
    $index++
    $full = $_.FullName
    $relName = $_.Name
    $short = ("F{0:X4}" -f $index) + [IO.Path]::GetExtension($relName)
    if ($short.Length -gt 12) { $short = ("F{0:X4}" -f $index) + ".DAT" }
    $id = "cmp$index"
    $guid = [guid]::NewGuid().ToString().ToUpperInvariant()
    [void]$sb.AppendLine("      <Component Id=`"$id`" Guid=`"$guid`">")
    [void]$sb.AppendLine("        <File Id=`"fil$index`" Source=`"$full`" Name=`"$relName`" ShortName=`"$short`" KeyPath=`"yes`" />")
    [void]$sb.AppendLine("      </Component>")
}
[void]$sb.AppendLine('    </ComponentGroup>')
[void]$sb.AppendLine('  </Fragment>')
[void]$sb.AppendLine('</Wix>')
$sb.ToString() | Set-Content -Path $filesWxs -Encoding UTF8

$outMsi = Join-Path $root "artifacts\IpmiFanControl-$Version.msi"
Write-Host "==> Building MSI -> $outMsi" -ForegroundColor Cyan
& wix build $wxs $filesWxs -arch x64 -o $outMsi
if ($LASTEXITCODE -ne 0) { throw "WiX build failed" }

Write-Host "MSI ready: $outMsi" -ForegroundColor Green
