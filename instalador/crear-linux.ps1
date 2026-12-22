# Crea en dist el .deb y la AppImage, desde Windows con WSL. La versión sale de src\Rastro.csproj.
# -Distro: cuál usar, si no es la predeterminada. Necesita dpkg, squashfs-tools y curl, que Ubuntu suele traer.
param([string]$Distro)
$ErrorActionPreference = 'Stop'
$raiz = Split-Path $PSScriptRoot
$obra = Join-Path $raiz 'obj\linux'
$salida = Join-Path $raiz 'dist'
$version = ([xml](Get-Content "$raiz\src\Rastro.csproj" -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Versión no válida en src\Rastro.csproj: '$version'" }

function Test-Salida($paso) { if ($LASTEXITCODE) { throw "Falló: $paso" } }
$wsl = if ($Distro) { @('-d', $Distro, '--') } else { @('--') }
function ConvertTo-Linux($ruta) { $r = wsl @wsl wslpath -a ($ruta -replace '\\', '/'); Test-Salida 'WSL'; $r }

Write-Host "Rastro $version para Linux"
foreach ($d in 'app', 'pruebas', 'iconos', 'licencias') {
    if (Test-Path "$obra\$d") { Remove-Item "$obra\$d" -Recurse -Force }
    New-Item "$obra\$d" -ItemType Directory -Force | Out-Null
}
New-Item $salida -ItemType Directory -Force | Out-Null

dotnet publish "$raiz\tests" -c Release -p:Linux=true --self-contained -o "$obra\pruebas" -v q
Test-Salida 'compilar las pruebas'
wsl @wsl (ConvertTo-Linux "$obra\pruebas\Tests")
Test-Salida 'las pruebas'

# Con .NET incluido, para que no haya que instalarlo.
dotnet publish "$raiz\linux" -c Release --self-contained -o "$obra\app" -v q
Test-Salida 'la publicación'

$dotnet = Split-Path (Get-Command dotnet).Source
Copy-Item "$raiz\src\letra\OFL.txt" "$obra\licencias\DM-Sans.txt"
Copy-Item "$raiz\src\logos\LICENSE.txt" "$obra\licencias\Logos-de-IA.txt"
Copy-Item "$dotnet\LICENSE.txt" "$obra\licencias\NET.txt"
Copy-Item "$dotnet\ThirdPartyNotices.txt" "$obra\licencias\NET-terceros.txt"

# El menú del escritorio quiere el ícono en PNG: es lo que lleva dentro el .ico.
$ico = [IO.File]::ReadAllBytes("$raiz\src\rastro.ico")
for ($i = 0; $i -lt [BitConverter]::ToUInt16($ico, 4); $i++) {
    $e = 6 + 16 * $i
    $lado = if ($ico[$e]) { [int]$ico[$e] } else { 256 }
    if ($lado -notin 16, 24, 32, 48, 64, 128, 256) { continue }
    $png = New-Object byte[] ([BitConverter]::ToInt32($ico, $e + 8))
    [Array]::Copy($ico, [BitConverter]::ToInt32($ico, $e + 12), $png, 0, $png.Length)
    [IO.File]::WriteAllBytes("$obra\iconos\$lado.png", $png)
}

wsl @wsl bash (ConvertTo-Linux "$raiz\linux\paquete\crear.sh") (ConvertTo-Linux "$obra\app") (ConvertTo-Linux "$obra\iconos") (ConvertTo-Linux "$obra\licencias") $version (ConvertTo-Linux $salida) (ConvertTo-Linux $obra)
Test-Salida 'los paquetes'

. "$PSScriptRoot\firmar.ps1"
Write-Nota "$salida\rastro_${version}_amd64.deb" "$salida\version-deb.json" $version 'deb'
Write-Nota "$salida\Rastro-x86_64.AppImage" "$salida\version-appimage.json" $version 'appimage'
