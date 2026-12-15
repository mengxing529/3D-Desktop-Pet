$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The .NET Framework 4 C# compiler is required.'
}
$wpf = Join-Path (Split-Path $compiler) 'WPF'
$references = @(
    'System.Drawing.dll'
    'System.Windows.Forms.dll'
    (Join-Path $wpf 'WindowsBase.dll')
    (Join-Path $wpf 'PresentationCore.dll')
    (Join-Path $wpf 'PresentationFramework.dll')
    'System.Xaml.dll'
    (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\System.Speech\v4.0_4.0.0.0__31bf3856ad364e35\System.Speech.dll')
    'System.Web.Extensions.dll'
)
$arguments = @('/nologo', '/target:winexe', '/optimize+', '/platform:x64', '/codepage:65001')
$arguments += '/out:' + (Join-Path (Split-Path $PSScriptRoot) '桌宠 无桌版.exe')
$arguments += '/resource:' + (Join-Path $PSScriptRoot '动捕\motion.bin') + ',motion.bin'
$dogPhoto = Join-Path $PSScriptRoot '狗狗原图.jpg'
if (Test-Path -LiteralPath $dogPhoto -PathType Leaf) {
    $arguments += '/resource:' + $dogPhoto + ',DogPhoto.jpg'
}
foreach($dll in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot '渲染库') -Filter 'SharpDX*.dll') {
    $arguments += '/reference:' + $dll.FullName
    $arguments += '/resource:' + $dll.FullName + ',' + $dll.Name
}
$arguments += $references | ForEach-Object { '/reference:' + $_ }
$arguments += Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | ForEach-Object FullName
& $compiler $arguments
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
