# 贡献指南

欢迎反馈问题、改进文档和提交 PR。开始较大功能前，建议先通过 Issue 讨论范围。

## 项目边界

- 不引入自己的常驻进程、托盘轮询或额外后台服务。
- 保持单 EXE、原生 WinForms 与系统自带组件；当前代码兼容 C# 5。
- 保存后的计划任务必须独立于 EXE、外部脚本、资源目录和网络。
- 定位须由用户主动确认；IP 位置必须标明粗略和 VPN／代理风险。
- 仅操作当前用户、带本项目标记的任务；不得覆盖其他软件任务。
- 更新配置不能丢失首次启用的原主题备份。

## 本机开发

使用 Windows PowerShell 5.1，在源码根目录执行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tests.ps1 -ValidateWindowsXml
```

构建不需要 NuGet、SDK 或 IDE。若修改 PowerShell 脚本，保留 UTF-8 BOM，避免 Windows PowerShell 5.1 误读中文；C# 源文件使用 UTF-8。

本机测试覆盖 57 项算法及输入检查、定位分支和缓存、配置往返、独立任务动作、内嵌计算、GUI 与赞助弹窗布局，以及任务 XML 只读验证。默认运行会读取当前任务并产生截图，但不会保存任务、切换主题或进行联网定位。

## CI 与无桌面环境

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tests.ps1 -AlgorithmOnly
```

GitHub Windows runner 不等同于已登录的 Windows 桌面，也不能保证定位接口或屏幕绘制可用。CI 仅保证构建、图片嵌入校验和离线算法检查；不代表 GUI、Windows 10 兼容性或真实主题切换已通过。GUI 与系统任务的变更需要本机验证。

不要在公共 CI 中自动启用 `-LiveLocation`、`-IntegrationSettings` 或分阶段集成测试。

## 可选实测

只有在用户明确同意且接受影响时才运行：

- `Tests.ps1 -LiveLocation`：请求实际位置或 IP 服务，不保存主题切换设置，不将坐标发给 Photon。
- `Tests.ps1 -IntegrationSettings`：创建隔离任务、短暂改变当前主题，结束时尝试恢复并清理；中断或权限错误时检查清理状态。
- `Integration.Tests.ps1`：高级分阶段测试，依次执行 `Prepare`、`RunSolar`、`RunFixed`、`Cleanup`。`Prepare` 之后需在文件管理器中删除本次测试的 `dist\AutoTheme.exe`，验证任务独立执行。不要删除其他文件；最后必须 `Cleanup` 并重新构建。

建议在专门的测试用户或虚拟机内运行系统实测，不在未授权的真实用户会话中执行。不要覆盖已有同名隔离任务或未清理的测试快照。遇到安全策略阻拦，先排查原因，不要求使用者关闭系统安全防护。

## 提交 PR

1. Fork 仓库并创建功能分支。
2. 控制改动范围，说明行为变化、测试证据与已知限制。
3. 修改可见功能时同步 README 与 CHANGELOG；修改定位行为时同步隐私说明。
4. 不提交 `dist/`、`release/`、`test-output/` 或未脱敏截图。
5. 日出日落／时区变更需增加跨日、夏令时或高纬度的对应测试。
6. 保留 MIT 许可声明与适用的素材说明。

二维码并非测试素材；不要重绘、压缩、裁剪或默认替换维护者的赞助图片。确需改变赞助逻辑时先说明理由和授权。

## 反馈问题

请使用 GitHub 问题模板，提供 Windows 版本、软件版本、使用模式、预期／实际行为与复现步骤。不要求提交真实精确坐标：可使用附近城市的公开示例或只说明时区。

疑似安全问题不要公开利用细节，先按 [SECURITY.md](SECURITY.md) 尝试私密反馈。
