# Crea dist\Rastro-<versión>-instalador.exe. La versión sale de src\Rastro.csproj.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$raiz = Split-Path $PSScriptRoot
$obra = Join-Path $raiz 'obj\instalador'
$salida = Join-Path $raiz 'dist'
$version = ([xml](Get-Content "$raiz\src\Rastro.csproj" -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Versión no válida en src\Rastro.csproj: '$version'" }

function Test-Salida($paso) { if ($LASTEXITCODE) { throw "Falló: $paso" } }

Write-Host "Rastro $version"
dotnet run --project "$raiz\tests"
Test-Salida 'las pruebas'

# Con .NET incluido, para que no haya que instalar nada más.
$app = Join-Path $obra 'app'
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
dotnet publish "$raiz\src" -c Release -r win-x64 --self-contained -o $app
Test-Salida 'la publicación'

# Licencias de lo que se distribuye con Rastro.
$licencias = (New-Item "$app\licencias" -ItemType Directory -Force).FullName
$dotnet = Split-Path (Get-Command dotnet).Source
$paquetes = (dotnet nuget locals global-packages --list) -replace '^[^:]+:\s*', ''
$webview = ([xml](Get-Content "$raiz\src\Rastro.csproj" -Raw)).SelectSingleNode("//PackageReference[@Include='Microsoft.Web.WebView2']").Version
Copy-Item "$raiz\src\letra\OFL.txt" "$licencias\DM Sans.txt"
Copy-Item "$dotnet\LICENSE.txt" "$licencias\NET.txt"
Copy-Item "$dotnet\ThirdPartyNotices.txt" "$licencias\NET, terceros.txt"
Copy-Item (Join-Path $paquetes "microsoft.web.webview2\$webview\LICENSE.txt") "$licencias\WebView2.txt"

# Inno Setup en versión portable dentro de obj: no se instala en Windows.
$inno = Join-Path $obra 'inno-6.7.4'
if (-not (Test-Path "$inno\ISCC.exe")) {
    $descarga = Join-Path $obra 'innosetup-6.7.4.exe'
    Invoke-WebRequest 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_4/innosetup-6.7.4.exe' -OutFile $descarga -UseBasicParsing
    if ((Get-FileHash $descarga -Algorithm SHA256).Hash -ne 'A549929319F9120716677C685535CA4671E4B937B5FDC87E2585F32D8EB30E8C') { throw 'La descarga de Inno Setup no coincide con la esperada' }
    $p = Start-Process $descarga -ArgumentList '/PORTABLE=1', '/CURRENTUSER', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/NOICONS', "/DIR=`"$inno`"" -Wait -PassThru
    if ($p.ExitCode) { throw "Falló: preparar Inno Setup ($($p.ExitCode))" }
}
& "$inno\ISCC.exe" /Qp "/DVersion=$version" "/DOrigen=$app" "/DSalida=$salida" "$PSScriptRoot\rastro.iss"
Test-Salida 'el instalador'

$exe = Get-Item "$salida\Rastro-$version-instalador.exe"
Write-Host ("{0} ({1:N1} MB)" -f $exe.FullName, ($exe.Length / 1MB))
Write-Host "SHA256 $((Get-FileHash $exe -Algorithm SHA256).Hash)"
