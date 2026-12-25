# Compila Libera RAM con el compilador de C# que ya trae Windows. Uso: .\build.ps1 [-Test]
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$salida = "$PSScriptRoot\dist"
New-Item -ItemType Directory -Force $salida | Out-Null

$comun = @('/nologo', '/utf8output', '/codepage:65001', '/optimize+', '/warnaserror+',
    '/r:System.Windows.Forms.dll,System.Drawing.dll', "/win32manifest:$PSScriptRoot\src\app.manifest")

function Compilar($nombre, $extra) {
    & $csc $comun "/out:$salida\$nombre" $extra "$PSScriptRoot\src\LiberaRAM.cs"
    if ($LASTEXITCODE) { throw "No se pudo compilar $nombre" }
}

Compilar 'LiberaRAM.exe' @('/target:winexe', '/main:LiberaRam.Program')
if ($Test) {
    Compilar 'Tests.exe' @('/target:exe', '/main:LiberaRam.Tests', "$PSScriptRoot\tests\Tests.cs")
    & "$salida\Tests.exe"
    if ($LASTEXITCODE) { throw 'Hay tests que fallan' }
}
Write-Host "Listo: $salida\LiberaRAM.exe"
