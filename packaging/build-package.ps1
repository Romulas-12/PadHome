# Збирає теку package: PadHome разом з оголошенням застосунку Windows. Нічого не встановлює.
# Встановлення потребує режиму розробника: Add-AppxPackage -Register package\AppxManifest.xml
param([string]$Out = (Join-Path (Split-Path $PSScriptRoot) 'package'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (Test-Path -LiteralPath $Out) {
    # Стираємо лише власну попередню збірку.
    if (-not (Test-Path -LiteralPath (Join-Path $Out 'PadHome.exe'))) { throw "$Out не схожа на збірку PadHome" }
    Remove-Item -LiteralPath $Out -Recurse
}
New-Item -ItemType Directory -Path $Out | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'AppxManifest.xml'), (Join-Path $PSScriptRoot 'CustomCapability.SCCD') $Out
Copy-Item (Join-Path $PSScriptRoot 'Assets'), (Join-Path $PSScriptRoot 'Public') $Out -Recurse

# Версія пакета завжди та сама, що й програми.
$version = ([xml](Get-Content -LiteralPath (Join-Path $root 'src\PadHome\PadHome.csproj') -Raw)).SelectSingleNode('//Version').InnerText
$manifest = Join-Path $Out 'AppxManifest.xml'
$text = [IO.File]::ReadAllText($manifest) -replace '(<Identity [^>]*Version=")[^"]*', "`${1}$version.0"
[IO.File]::WriteAllText($manifest, $text)

# resources.pri каже Windows, яка іконка для якого розміру. Інструмент Microsoft беремо з NuGet.
dotnet restore (Join-Path $root 'tools\IconMaker') --nologo -v quiet
$packages = (dotnet nuget locals global-packages --list) -replace '^[^:]+:\s*', ''
$makepri = Get-ChildItem (Join-Path $packages 'microsoft.windows.sdk.buildtools') -Recurse -Filter makepri.exe | Where-Object FullName -like '*\x64\*' | Select-Object -Last 1
if (-not $makepri) { throw 'Не знайдено makepri.exe' }
$config = Join-Path ([IO.Path]::GetTempPath()) 'padhome-priconfig.xml'
& $makepri.FullName createconfig /cf $config /dq en-US /o | Out-Null
# Усі розміри лишаємо в одному файлі, а не в окремих пакетах.
$xml = [xml](Get-Content -LiteralPath $config -Raw)
foreach ($node in @($xml.SelectNodes('//packaging'))) { [void]$node.ParentNode.RemoveChild($node) }
$xml.Save($config)
& $makepri.FullName new /pr $Out /cf $config /mn (Join-Path $Out 'AppxManifest.xml') /of (Join-Path $Out 'resources.pri') /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makepri не вдався' }
Remove-Item -LiteralPath $config

dotnet publish (Join-Path $root 'src\PadHome') -c Release -o $Out --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Збірка не вдалася' }
$built = (Get-Item -LiteralPath (Join-Path $Out 'PadHome.dll')).VersionInfo.FileVersion
if ($built -ne $version) { throw "У файлі версія $built, а не ${version}. PadHome не бачила б оновлень" }
foreach ($store in Get-ChildItem (Join-Path $root 'stores'), (Join-Path $root 'extras') -Directory) {
    dotnet build $store.FullName -c Release --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "Модуль $($store.Name) не зібрався" }
}
Copy-Item (Join-Path $root 'src\PadHome\bin\Release\net10.0-windows10.0.22621.0\modules') $Out -Recurse
# Опис для налагодження користувачеві не потрібен.
Remove-Item -Path (Join-Path $Out '*.pdb')
Write-Output "Готово: $Out"
