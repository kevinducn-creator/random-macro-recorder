$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = Join-Path $PSScriptRoot 'Recorder.cs'
$output = Join-Path $PSScriptRoot '鼠标键盘录制器.exe'
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /main:ActionRecorder.Program "/out:$output" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll $source
if ($LASTEXITCODE -ne 0) { throw 'Build failed. Close the application before rebuilding.' }
Write-Host "Built: $output"
