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
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash
Write-Host "SHA256 $hash"

# version.json firmado: sin él, los Rastro instalados no aceptan esta versión. La clave vive fuera del repositorio.
$clave = Join-Path $env:USERPROFILE '.rastro\firma.key'
$nota = Join-Path $salida 'version.json'
if (Test-Path $nota) { Remove-Item $nota } # la de otra versión no vale
if (Test-Path $clave) {
    $cng = [Security.Cryptography.CngKey]::Import([Convert]::FromBase64String([IO.File]::ReadAllText($clave)), [Security.Cryptography.CngKeyBlobFormat]::Pkcs8PrivateBlob)
    $firma = (New-Object Security.Cryptography.ECDsaCng $cng).SignData([Text.Encoding]::UTF8.GetBytes("Rastro|$version|$($exe.Length)|$hash"), [Security.Cryptography.HashAlgorithmName]::SHA256)
    [IO.File]::WriteAllText($nota, (ConvertTo-Json ([ordered]@{ version = $version; size = $exe.Length; sha256 = $hash; firma = [Convert]::ToBase64String($firma) })))
    Write-Host "Firmado: $nota"
}
else { Write-Warning "No está ${clave}: el instalador sirve, pero no como actualización automática." }
