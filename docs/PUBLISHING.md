# GitHub 发布准备

当前资料仅在本地准备，不代表已创建 GitHub 仓库、提交代码、推送或发布 Release。

## 可直接填写的仓库资料

- 建议仓库名：`windows-auto-theme`（名称是否可用以你的 GitHub 账号为准）。
- 中文名称：AutoTheme · 自动主题。
- Description：`轻量 Windows 深浅色主题自动切换：离线日出日落或自定义时间，写入计划任务后无需常驻，单 EXE。`
- Topics：`windows`、`dark-mode`、`light-mode`、`task-scheduler`、`winforms`、`csharp`、`powershell`、`sunrise-sunset`、`offline`。
- 可见性：准备公开开源时选择 Public。
- License：MIT；仓库内已提供 LICENSE，不需要 GitHub 再生成。
- Website：没有独立官网时可留空，不填虚构地址。

## 发布前清单

- [ ] 确认 LICENSE 的版权署名符合实际；当前采用 `AutoTheme contributors`，可按真实维护者信息调整。
- [ ] 确认微信赞助二维码可公开，头像等素材具有使用授权；二维码不在代码 MIT 许可范围内。
- [ ] 检查源码与打包清单，不含真实坐标、SID、用户名、私人路径、任务 XML 或主题备份。
- [ ] 不上传根目录 `gui-preview.png`、`sponsor-preview.png` 或 `test-output/`；当前未提供公开主界面截图。
- [ ] 保留 `Resources/SponsorWechat.png`，否则原项目无法直接构建。
- [ ] 完成本机只读测试；系统切换实测只能在授权环境执行。
- [ ] 如需发布前安全检查，单独安排；构建、测试和资料检查不等于完整安全审查。
- [ ] 将 CHANGELOG 的待发布条目整理为真实版本与日期，确认版本号。

## 本地发布包

建议首个公开版本为 `v0.1.0`。在源码根目录执行：

```powershell
# 构建与离线算法测试，生成白名单源码包、Windows 发布包、EXE 和校验清单
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Prepare.Release.ps1 -Version 0.1.0

# 有交互桌面时可加 -DesktopTests，额外运行本机 GUI 与 XML 只读验证
# 同一个版本的产物已存在时脚本会拒绝覆盖；重新打包可使用新的预发布版本号
```

输出位于 `release/0.1.0/`：

| 文件 | 用途 |
| --- | --- |
| `AutoTheme.exe` | 直接下载的单 EXE |
| `AutoTheme-v0.1.0-windows.zip` | EXE、许可、素材说明、README 与发布说明 |
| `AutoTheme-v0.1.0-source.zip` | 仅白名单源文件、资源、文档和 GitHub 配置 |
| `SHA256SUMS.txt` | 上述 EXE 和两个 ZIP 的 SHA256 |

源码 ZIP 可解压到新的工作目录直接构建，内含隐藏的 `.github` 配置和 `.gitignore`。它不包含 `.git` 历史、本机截图、正式任务设置或测试快照。

## 创建仓库并上传源码

1. 登录 GitHub，创建空的 `windows-auto-theme` 仓库。
2. 不勾选自动初始化 README、LICENSE 或 `.gitignore`，避免和本地文件重复。
3. 推荐将源码 ZIP 解压到新目录，在该目录使用 Git。以下命令只是操作示例，**尚未替你执行**：

```powershell
git init -b main
git add .
git status --short
# 确认暂存清单仅有预期源码、资源和资料后再执行以下命令
# Git 提交身份由你自己配置；不要将私人信息当作源码提交
git commit -m "Initial open-source release"
git remote add origin https://github.com/YOUR_ACCOUNT/windows-auto-theme.git
git push -u origin main
```

将 `YOUR_ACCOUNT` 替换为自己的账号。提交／推送前再次确认目录与文件清单；`.gitignore` 不会移除已跟踪的私人文件，公开前也需要检查历史。

也可使用 GitHub 网页上传源码，但应确认 `.github/workflows/ci.yml`、`.github/ISSUE_TEMPLATE/` 和 `.gitignore` 等隐藏路径确实被上传。不要把整个本机工作区拖进去。

## GitHub Actions

仓库配置包含 Windows CI，在 push、PR 或手动运行时构建、检查资源、执行离线算法测试并打包。产物通过 `upload-artifact` 上传，**不自动创建 Release**。

- CI 只使用只读仓库权限，不调用公网定位，不读取正式主题设置。
- Actions 中打包版本为 `0.1.0-ci.<run_number>`，仅用于识别构建产物，不代替正式版本。
- 首次运行需在 GitHub 上确认成功；本地验证不能证明云端 runner 的完整兼容性。
- Artifact 是构建产物下载，不等于公开 Releases 下载。

## 发布 Release

1. 确认 main 分支及 CI 状态，在 GitHub 打开 Releases → Draft a new release。
2. 选定实际源码提交，新建 Tag `v0.1.0`，标题建议 `AutoTheme v0.1.0 · 首个公开版本`。
3. 复制 [RELEASE_NOTES.md](RELEASE_NOTES.md) 并按真实版本、测试结果与限制调整。
4. 上传本地生成的 EXE、Windows ZIP、源码 ZIP 和 `SHA256SUMS.txt`。
5. 再核对附件与版本后由维护者发布。当前没有自动上传或发布操作。

使用者可以用以下命令计算下载文件的哈希，并与清单中对应文件比较：

```powershell
Get-FileHash .\AutoTheme.exe -Algorithm SHA256
```

## 仓库设置建议

启用 Issues；如可用，在 Security 设置中启用 Private vulnerability reporting。首次 CI 成功后，可根据团队情况设置 main 分支保护和要求 PR 通过 CI。

GitHub 的 FUNDING.yml 不能直接展示微信二维码；本项目通过 README 和内嵌赞助按钮提供入口，不填写虚构的赞助平台账号。
