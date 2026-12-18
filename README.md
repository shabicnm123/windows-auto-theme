# AutoTheme · 自动主题

轻量的 Windows 浅色／深色主题自动切换工具。配置一次，由 Windows 计划任务到点执行；不需要常驻程序或托盘，保存后可以退出，甚至删除 EXE。

采用 C# 5、WinForms 与 Windows 自带的 .NET Framework，交付单个 `AutoTheme.exe`。无需安装第三方库、.NET SDK 或额外后台服务。当前构建约 242 KB，大小以实际发布版本为准。

> “不常驻”不等于完全不启动进程：任务触发时，Windows 会短暂运行系统 PowerShell，完成计算和切换后退出。

## 功能

- **日出日落模式**：根据经纬度在本地计算，保存位置后断网也能自动切换。
- **固定时间模式**：默认 07:00 浅色、19:00 深色，可自定义，支持跨午夜时间段。
- **主动定位**：优先现代 Windows 定位，失败时尝试明确标注的 IP 粗略定位；也可手动填写。
- **国家显示**：自动查询或手动修改；国家名称不决定日出日落，实际使用经纬度和电脑时区。
- **恢复与关闭**：重新打开软件即可读回设置、更新或关闭自动切换；可选择恢复首次启用前的主题。
- **休眠补跑**：登录、解锁、恢复以及系统时间变化时校正当前应有的主题，不主动唤醒电脑。
- **极昼／极夜**：分别按浅色／深色处理。
- **自愿赞助**：顶部绿色按钮展示内嵌的微信二维码，显示图片无需联网，不影响任何功能。

## 系统要求

- 面向 Windows 10／11 设计，目前已在 Windows 11 验证。Windows 7／8、Windows Server 和受限企业环境不保证兼容。
- Windows PowerShell 5.1、.NET Framework 4.8 或更高版本，以及正常工作的任务计划程序。这些通常由 Windows 提供；被精简或禁用的组件可能需要恢复。
- 使用当前登录的 Windows 用户。正常配置不要求主动提权，也不保存账号密码。
- 电脑时间与时区需正确；自动定位需要可用的定位服务或网络。手动位置、固定时间以及保存后的调度不需要联网。

## 下载与使用

发布后，请从本仓库的 **Releases** 下载 `AutoTheme.exe` 或发布 ZIP；首次发布前也可以按下方步骤自行编译。

1. 打开 `AutoTheme.exe`，选择“日出日落”或“自定义固定时间”。
2. 日出日落模式：手动填写经纬度，或点击“自动获取位置”，阅读并确认隐私提示。IP 粗略位置可能是 VPN／代理出口，请核对。
3. 固定时间模式：设置浅色与深色时间，不需要填写经纬度。
4. 点击“预览时间”，检查位置、时间和电脑时区。
5. 点击“启用／更新”。首次启用会保存原主题，且立即按当前时间校正主题。
6. 保存成功后可以关闭或删除 EXE，保留计划任务即可继续运行。

### 修改、关闭与恢复

重新下载或打开软件，会读取同一 Windows 用户保存的设置。修改后需再次点击“启用／更新”；“刷新状态”只读取状态，不保存修改。

点击“关闭自动切换”会停止并删除本软件的任务，默认保留当前主题。需要恢复时，先勾选“关闭时恢复启用前的主题”。如恢复失败，软件会保留已停止的任务和备份，供再次尝试。

**仅删除 EXE 不会关闭自动切换。** 请先通过软件关闭功能，再删除 EXE。

## 工作原理

```text
GUI：选择模式、确认位置、预览并保存
  └─ 当前用户的 Windows 计划任务 AutoTheme-<用户 SID>
       ├─ Description：版本化配置及首次启用的主题备份
       ├─ Action：完整内嵌的 PowerShell 执行逻辑
       └─ 到点／登录／解锁／恢复 → 离线计算 → 切换主题 → 退出
```

固定模式创建每日切换触发器；太阳模式每天刷新，并生成下一次日出与日落触发器。任务不依赖 EXE 路径、旁置脚本、图片、工作目录或网络。

主题切换只修改当前用户 `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize` 下的 `AppsUseLightTheme` 与 `SystemUsesLightTheme`，然后广播设置变化，不重启 Explorer。

软件不自动安装 Windows 服务、不添加自己的后台轮询、不在关闭 GUI 后保留托盘。Windows 自身的任务计划服务仍是系统运行组件。

## 隐私与外部服务

- 只有主动获取位置并确认提示后，定位流程才会使用相关服务；程序无内置遥测、自动更新或账号系统。
- Windows 定位成功、且无法复用国家缓存时，会向 [Photon](https://photon.komoot.io/) 发送经纬度查询国家；网络服务也会看到请求的出口 IP。
- Windows 定位失败时，会向 [ipwho.is](https://ipwho.is/) 查询 IP 粗略位置。该服务会看到出口 IP，国家直接使用其结果，不再将这组坐标发送给 Photon。
- 坐标、国家、位置来源、设置与原主题备份保存于本机计划任务描述中；Base64 只是编码，**不是加密**。能读取任务的本机用户或管理员可能看到这些信息。
- 保存后的自动切换不向上述服务发送请求；第三方服务自身的数据处理由其政策决定。

完整说明见 [隐私说明](docs/PRIVACY.md)。

## 限制与常见问题

- 关机、睡眠或尚未登录时不能实时切换，恢复／登录后校正。任务不会主动唤醒电脑。
- 日出日落采用本地天文近似算法，结果不考虑当地地形、建筑遮挡或天气。
- 移动城市后需主动更新位置；软件不持续追踪位置，也不根据国家自动修改电脑时区。
- Windows 定位也可能给出 IP 来源；“Windows 定位”并不保证 GPS 级精度。
- 自动定位失败可手动输入或使用固定时间；国家查询失败不丢弃有效坐标。
- 部分应用不跟随 Windows 配色，需要应用自身支持。
- 同时使用其他主题切换工具，可能相互覆盖；建议仅启用一种自动切换方案。
- 系统策略可能限制任务、定位、注册表或 PowerShell。请根据实际报错排查，不要为运行软件关闭安全防护。
- 发布 EXE 默认未做代码签名，Windows 可能提示未知发布者。请确认来源并核对 SHA256，有疑虑时自行构建。

## 从源码构建

在源码根目录打开 Windows PowerShell：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

输出为 `dist\AutoTheme.exe`。无需 NuGet、MSBuild 或额外 SDK；脚本调用系统 `.NET Framework` 目录中的 `csc.exe`。

`Worker.ps1` 与 `Resources\SponsorWechat.png` 都以资源形式嵌入 EXE。构建会检查任务命令长度，并通过 SHA256 验证内嵌赞助图片与源文件完全一致。

如需换成你有权使用的二维码：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -SponsorImagePath "C:\图片\自己的二维码.png"
```

该参数会覆盖源码目录中的赞助图片；发布衍生版本前请检查赞助对象与相关说明。资源许可见 [素材说明](ASSET_NOTICE.md)。

## 测试与打包

```powershell
# 本机桌面：离线算法、配置、内嵌预览、GUI、赞助弹窗及只验证任务 XML
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tests.ps1 -ValidateWindowsXml

# CI／无交互桌面：仅离线算法与输入检查
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Tests.ps1 -AlgorithmOnly

# 构建、执行离线算法测试，并生成源码包、发布包与 SHA256 清单
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Prepare.Release.ps1 -Version 0.1.0
```

默认测试和 `-ValidateWindowsXml` 不修改主题、不保存任务、不联网定位。桌面测试会短暂打开本软件窗口并生成本机截图，截图可能含个人信息，已设置忽略，不能直接公开。

`-LiveLocation` 是可选联网定位实测；`-IntegrationSettings` 以及 `Integration.Tests.ps1` 是会改变主题并创建隔离任务的测试，仅在明确授权的本机环境运行，**不在 CI 中自动执行**。详见 [贡献指南](CONTRIBUTING.md)。

GitHub Actions 配置会构建 EXE、检查资源完整性、运行离线算法测试、生成发布包并上传产物，不自动发布 Release，也不运行桌面、定位或任务实测。

## 源码结构

| 文件 | 作用 |
| --- | --- |
| `MainForm.cs` | 设置界面与赞助弹窗 |
| `Program.cs` | 入口、命令行自检与桌面测试 |
| `AppConfig.cs` | 版本化配置、校验及序列化 |
| `LocationProvider.cs` | Windows 定位、IP 兜底、国家查询与缓存 |
| `TaskSchedulerService.cs` | 当前用户任务、主题备份与恢复 |
| `Worker.ps1` | 离线太阳算法、调度刷新与实际切换 |
| `build.ps1` | 单 EXE 构建与资源校验 |
| `Tests.ps1` / `Integration.Tests.ps1` | 只读测试与可选隔离实测 |
| `Prepare.Release.ps1` | 白名单打包，排除本机截图与测试产物 |

## 贡献、发布与许可

欢迎提交 Issue 和 PR，请勿上传真实坐标、用户 SID、任务导出、账号信息或未脱敏截图。

- [贡献指南](CONTRIBUTING.md)
- [安全问题反馈](SECURITY.md)
- [GitHub 发布步骤与仓库资料](docs/PUBLISHING.md)
- [版本记录](CHANGELOG.md)

源码采用 [MIT License](LICENSE)。微信名称、商标及赞助图片不因代码开源而自动取得授权，详见 [素材说明](ASSET_NOTICE.md)。

赞助完全自愿，不影响任何功能。打开顶部“赞助支持”即可查看微信二维码。
