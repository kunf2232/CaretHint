# CaretHint

Windows 11 微软拼音状态提示工具。首次点入输入框、切换中英文或按下 Caps Lock 时，文字光标右侧会短暂浮现当前状态，约一秒后淡出。

![浅色和深色背景下的中文、英文与大写锁定提示](docs/preview.png)

**[下载 CaretHint.exe](https://github.com/kunf2232/CaretHint/releases/latest/download/CaretHint.exe)** · [版本记录](https://github.com/kunf2232/CaretHint/releases) · [反馈问题](https://github.com/kunf2232/CaretHint/issues)

## 使用

1. 将单文件 EXE 放在固定文件夹中，双击运行。适用于 Windows 11 x64，使用系统自带的 .NET Framework。
2. 点入输入框即可查看当前状态。同一输入框内连续点击不会重复提示。按 Shift 切换微软拼音时，**中** 表示中文，**A** 表示英文，**⇪** 表示大写锁定。关闭大写锁定后会显示当前输入模式。
3. 右键点击系统托盘的蓝色「中」图标，可以预览提示、开关「点入输入框时提示」、设置登录时启动或退出。点击提示默认开启，关闭后仍保留输入模式切换提示。登录时启动默认关闭。

更新时先从托盘退出，再替换原文件。卸载时先取消登录时启动，退出后删除 EXE 即可。

## 光标定位与隐私

- 提示不接收键盘焦点。光标右侧空间不够时，提示会移到左侧。
- 从任务栏打开 Windows 搜索时，搜索框获得焦点后会自动提示。若系统搜索面板遮挡提示，程序会优先将提示移至面板上方，空间不足时尝试其他边缘。
- 优先读取系统光标位置，再通过 Windows 辅助功能接口查询插入点和文本范围的边界。资源管理器的空搜索框有时不提供插入点坐标，此时会根据输入框边界估算起点。
- 部分自绘控件可能无法识别首次点击或提供光标位置。微信会在窗口右下方显示提示，其他应用会尝试在输入控件或窗口内显示。实际位置可能随应用版本变化。
- 本地运行，无需联网，不截图，不记录输入内容。开启点击提示时，程序通过 Windows 原始输入接口接收鼠标事件，用主键点击位置和焦点判断是否进入输入框。点击提示偏好保存在当前用户注册表 HKCU\Software\CaretHint 下。启用登录时启动会写入当前用户的 Windows 启动项。

## 从源码构建

在 Windows 11 x64 上下载并解压源码，进入项目根目录，在 PowerShell 中运行以下命令。

~~~powershell
.\build.cmd
~~~

脚本通过 Windows PowerShell 和系统 UI Automation 类型库生成临时的 NativeUIA.dll，再用 .NET Framework 自带的 C# 编译器将互操作类型嵌入 CaretHint.exe。只需分发 EXE 和许可证，无需携带临时 DLL。

## 许可

[MIT License](LICENSE)
