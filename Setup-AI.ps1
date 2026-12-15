# Requires PowerShell 7 and Python 3.11 x64.
param([string]$Python = "python", [string]$Checkpoint)
$ErrorActionPreference = "Stop"
$config = Join-Path $PSScriptRoot "程序文件/python.local.txt"
if (Test-Path -LiteralPath $config) { throw "已有 Python 配置，请检查后手动配置，以免覆盖。" }
$modelDir = Join-Path $PSScriptRoot "角色库/TripoSR"
$model = Join-Path $modelDir "model.ckpt"
$expected = "429E2C6B22A0923967459DE24D67F05962B235F79CDE6B032AA7ED2FFCD970EE"
$envDir = Join-Path $PSScriptRoot ".pet-python"
& $Python -c "import sys,struct;sys.exit(0 if sys.version_info[:2]==(3,11) and struct.calcsize('P')==8 else 1)"
if ($LASTEXITCODE) { throw "请指定 Python 3.11 x64。" }
New-Item -ItemType Directory -Force $modelDir | Out-Null
if (!(Test-Path -LiteralPath $model)) {
    $temp = Join-Path $modelDir ([guid]::NewGuid().ToString()+".part")
    try {
        if ($Checkpoint) { Copy-Item -LiteralPath $Checkpoint -Destination $temp }
        else {
            Write-Host "正在从 Hugging Face 下载 TripoSR 模型，约 1.68 GB。"
            Invoke-WebRequest -Uri "https://huggingface.co/stabilityai/TripoSR/resolve/main/model.ckpt" -OutFile $temp
        }
        if ((Get-FileHash -LiteralPath $temp).Hash -ne $expected) { throw "模型校验失败，请检查下载来源及版本。" }
        [IO.File]::Move($temp,$model)
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}
if ((Get-FileHash -LiteralPath $model).Hash -ne $expected) { throw "已有模型校验失败，未覆盖原文件。" }
& $Python -m venv $envDir
if ($LASTEXITCODE) { throw "创建虚拟环境失败。" }
$runtime = Join-Path $envDir "Scripts/python.exe"
& $runtime -m pip install --only-binary=:all: numpy scipy scikit-image Pillow "torch>=2.6,<3"
if ($LASTEXITCODE) { throw "依赖安装失败，请检查网络与磁盘空间。" }
& $runtime -c "import torch, numpy, scipy, PIL, skimage"
if ($LASTEXITCODE) { throw "依赖检测失败。" }
[IO.File]::WriteAllLines($config,[string[]]@($runtime,$runtime))
Write-Host "已配置 TripoSR。请在控制面板选择「单图 AI · 静态检视」，导入透明背景 PNG。"
