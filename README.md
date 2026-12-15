# 3D桌宠

Windows 透明桌面伙伴。角色会跟着键鼠操作抬手、敲键和点击，空闲时可以放松待机。支持拖动旋转、按键气泡、角色切换和 Direct3D 11 渲染。

## 下载即用

**[下载 Windows 64 位便携版](https://github.com/mengxing529/3D-Desktop-Pet/releases/download/v1.0.0/3D-Desktop-Pet-win-x64.zip)** · [全部下载与校验值](https://github.com/mengxing529/3D-Desktop-Pet/releases/tag/v1.0.0)

1. 在 Windows 10 或 11 上把 ZIP 完整解压到可写文件夹，双击「桌宠 无桌版.exe」。需要 .NET Framework 4.8，基础版不用安装 Python。程序未签名。
2. 右键桌宠打开控制面板，选择青屿或霁蓝，试按 A、L。左键拖动旋转，Shift 加左键拖动窗口。右键菜单或托盘可退出。
3. 导入自己的图片时，基础版请选择「照片浮雕 · 快速导入」。单图 AI 需要下方的扩展。

![青屿、霁蓝和扩展角色星铃的程序实录](demo.gif)

### 选装原创角色「星铃」

[下载星铃角色包](https://github.com/mengxing529/3D-Desktop-Pet/releases/download/v1.0.0/Starbell.zip)。退出桌宠，把压缩包里的「角色库」合并到 EXE 旁。确认文件位于 `角色库/模型/星铃.skin.glb`，重启后右键切换角色。可选择「陪伴模式 → 散步陪伴」，移开鼠标后停手几秒。

### 选装单图 AI

[下载 TripoSR 扩展](https://github.com/mengxing529/3D-Desktop-Pet/releases/download/v1.0.0/TripoSR-addon.zip)，将内容解压到 EXE 所在目录。需要 Python 3.11 x64、PowerShell 7 和数 GB 可用空间。在此目录运行 `./Setup-AI.ps1`。安装器会下载 [TripoSR 权重](https://huggingface.co/stabilityai/TripoSR/blob/main/model.ckpt)（约 1.68 GB），核对 SHA-256，并在独立环境安装 Python 依赖。若自动下载不可用，可从上述链接自行获取文件，再运行 `./Setup-AI.ps1 -Checkpoint ./model.ckpt`。

控制面板选择「单图 AI · 静态检视」，导入主体清楚、背景透明的 PNG。支持 CPU 推理。此包不含自动抠图、混元多视角重建、本地聊天及通用动作绑定所需的其他模型。安装后请保持程序目录不变。

## 从源码编译

在 64 位 Windows 上安装 .NET Framework 4.8，使用 PowerShell 7 在仓库根目录运行以下命令。

```powershell
./程序文件/Build.ps1
& './桌宠 无桌版.exe'
```

首次启动可用代码生成的内置角色「青屿」「小岚」「霁蓝」「橘团」。基础操作不需要 Python 或 AI 权重。

- 右键桌宠打开控制面板，切换角色或退出。
- 左键拖动旋转，双击回正。按住 Shift 拖动可移动窗口，滚轮调整大小。
- 切换到「青屿」，交替按 A 和 L，移动鼠标或点击左右键，观察双手和按键气泡。
- 程序使用 Windows 原始输入接收其他窗口中的键鼠操作。按键名称可能出现在屏幕上，录屏或输入敏感信息前可关闭「显示键鼠气泡」或退出桌宠。

## 公开版范围

公开版包含 C# 应用源码、Python 建模脚本、动作数据和渲染依赖。个人照片、角色库、第三方动漫角色模型与贴图、设置、预览、预编译桌宠和 AI 权重均未收录。程序会在本地创建角色库，请在有写入权限的目录中运行。

散步陪伴和全身动捕需要适配的骨骼资源。可运行 `python 程序文件/StarBot.py` 生成原创机器人，需要 NumPy、SciPy、Pillow 和 scikit-image。专用绑定脚本依赖对应的网格和标定，不能直接套用到任意图片。部分开发测试依赖未公开的素材。

使用可选功能时，在本机创建 UTF-8 文本文件 `程序文件/python.local.txt`。第一行填图像处理环境的 Python 解释器绝对路径，第二行填 PyTorch 和对话环境的解释器绝对路径，无需引号。此文件已被 Git 忽略。

如果自行放入 `程序文件/狗狗原图.jpg`，构建时会将该照片嵌入本机 EXE。分享自行编译的程序前请确认素材可分享。

## 依赖与致谢

- [SharpDX 许可](程序文件/渲染库/License.txt)
- [CMU 动作捕捉数据及 Bruce Hahne 的 BVH 转换说明](程序文件/动捕/READMEFIRST.txt)

The data used in this project was obtained from mocap.cs.cmu.edu. The database was created with funding from NSF EIA-0196217.
