# Compila Etichette.exe e il menu del tasto destro (Etichette.Shell.dll) con il compilatore C#
# incluso in Windows (.NET Framework 4.x): nessuna installazione richiesta.
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = Join-Path $PSScriptRoot 'src\*.cs'
$shell = Join-Path $PSScriptRoot 'src\shell\*.cs'
$core = Join-Path $PSScriptRoot 'src\Core.cs'
$out = Join-Path $PSScriptRoot 'Etichette.exe'
$dll = Join-Path $PSScriptRoot 'Etichette.Shell.dll'
$ico = Join-Path $env:TEMP 'etichette-app.ico'
$refs = @('/r:System.Windows.Forms.dll', '/r:System.Drawing.dll')
$common = @('/nologo', '/target:winexe', '/optimize+') + $refs + @("/out:$out")

# 1) compila, 2) genera l'icona con l'app stessa, 3) ricompila con l'icona incorporata
& $csc @common $src
if ($LASTEXITCODE) { throw 'Compilazione non riuscita' }
Start-Process -Wait -FilePath $out -ArgumentList '--make-icon', "`"$ico`""
& $csc @common "/win32icon:$ico" $src
if ($LASTEXITCODE) { throw 'Compilazione non riuscita' }

# menu del tasto destro: dll caricata da Esplora file
& $csc /nologo /target:library /optimize+ @refs "/out:$dll" $core $shell
if ($LASTEXITCODE) { throw 'Compilazione del menu non riuscita' }
Write-Host "Creati $out e $dll"
