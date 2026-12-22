# Firma lo que se publica. Sin esa firma, los Rastro instalados no lo aceptan. La clave vive fuera del repositorio.
function Write-Nota($archivo, $nota, $version, $tipo) {
    if (Test-Path $nota) { Remove-Item $nota } # la de otra versión no vale
    $archivo = Get-Item $archivo
    $hash = (Get-FileHash $archivo -Algorithm SHA256).Hash
    Write-Host ("{0} ({1:N1} MB)" -f $archivo.FullName, ($archivo.Length / 1MB))
    Write-Host "SHA256 $hash"
    $clave = Join-Path $env:USERPROFILE '.rastro\firma.key'
    if (-not (Test-Path $clave)) { Write-Warning "No está ${clave}: sirve para instalar, pero no como actualización automática."; return }
    $texto = (@('Rastro') + @($tipo | Where-Object { $_ }) + @($version, $archivo.Length, $hash)) -join '|'
    $cng = [Security.Cryptography.CngKey]::Import([Convert]::FromBase64String([IO.File]::ReadAllText($clave)), [Security.Cryptography.CngKeyBlobFormat]::Pkcs8PrivateBlob)
    $firma = (New-Object Security.Cryptography.ECDsaCng $cng).SignData([Text.Encoding]::UTF8.GetBytes($texto), [Security.Cryptography.HashAlgorithmName]::SHA256)
    [IO.File]::WriteAllText($nota, (ConvertTo-Json ([ordered]@{ version = $version; size = $archivo.Length; sha256 = $hash; firma = [Convert]::ToBase64String($firma) })))
    Write-Host "Firmado: $nota"
}
