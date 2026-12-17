[CmdletBinding()]
param([switch]$Test)
$ErrorActionPreference = 'Stop'

# Run from a clean source checkout. Keep build tools and test fixtures outside the app.
$root = $PSScriptRoot
$src = Join-Path $root 'src'
$tests = Join-Path $root 'tests'
$compilerRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $compilerRoot 'csc.exe'
if (!(Test-Path -LiteralPath $csc -PathType Leaf)) { throw 'The 64-bit .NET Framework C# compiler is required.' }

$artifacts = Join-Path $root 'artifacts'
if (!(Test-Path -LiteralPath $artifacts)) { $null = New-Item -ItemType Directory -Path $artifacts }
if ((Get-Item -LiteralPath $artifacts).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link in artifacts.' }
$job = Join-Path $artifacts ('v1.4.0-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
$null = New-Item -ItemType Directory -Path $job
$dist = Join-Path $job 'ProjectFolders'
$null = New-Item -ItemType Directory -Path $dist
$app = Join-Path $dist '项目文件夹.exe'
$wpf = Join-Path $compilerRoot 'WPF'
$common = @('/nologo','/utf8output','/codepage:65001','/optimize+','/warnaserror+','/platform:anycpu',
    '/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll',"/lib:$wpf",
    '/reference:WindowsBase.dll','/reference:PresentationCore.dll','/reference:PresentationFramework.dll','/reference:System.Xaml.dll')
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
try {
    $env:TEMP = $job
    $env:TMP = $job
    $maker = Join-Path $job 'IconWriter.exe'
    $icon = Join-Path $job 'project.ico'
    & $csc @common /target:exe "/out:$maker" (Join-Path $src 'IconWriter.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Icon tool compile failed.' }
    & $maker $icon
    if ($LASTEXITCODE -ne 0) { throw 'Icon generation failed.' }
    $view = Join-Path $src 'MultiOutline.xaml'
    $inputs = @('MultiApp.cs','MultiMenu.cs','Catalog14.cs','CreationPlan.cs','ExplorerRename.cs',
        'TemplateFile.cs','TreeSession.cs','TreeModel.cs','MultiEditor.cs') | ForEach-Object { Join-Path $src $_ }
    & $csc @common /target:winexe "/out:$app" "/win32icon:$icon" "/resource:$view,Outline.xaml" @inputs
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }

    $samples = Join-Path $root 'samples'
    foreach($name in '目录结构.txt','模板索引.txt','模板') {
        Copy-Item -LiteralPath (Join-Path $samples $name) -Destination $dist -Recurse
    }
    Copy-Item -LiteralPath (Join-Path $root 'docs\使用说明.txt') -Destination $dist
    if ($Test) {
        $check = Join-Path $job 'checks'
        Copy-Item -LiteralPath $dist -Destination $check -Recurse
        $underTest = Join-Path $check '项目文件夹.exe'
        $suites = [ordered]@{
            Core = @('MultiChecks.cs','CoreChecks.cs','TreeChecks.cs','CatalogChecks14.cs')
            TreeUI = @('VisualChecks.cs')
            TemplatesUI = @('TemplateControls14.cs')
        }
        foreach ($suite in $suites.Keys) {
            $files = @($suites[$suite] | ForEach-Object { Join-Path $tests $_ })
            $runner = Join-Path $check ($suite + '.exe')
            & $csc @common /target:exe "/reference:$underTest" "/out:$runner" @files
            if ($LASTEXITCODE -ne 0) { throw "Test compile failed ($suite)." }
            & $runner
            if ($LASTEXITCODE -ne 0) { throw "Tests failed ($suite)." }
        }
    }
    Write-Output "App: $dist"
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
}
