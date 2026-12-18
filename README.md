# VPN Desk

Windows VPN 软件管理器：统一添加，一键互斥切换。

![界面预览](development/docs/preview.png)

## 使用

下载发行包，解压后双击 `VPN Desk.exe`。

- **添加 VPN / 扫描文件夹**：登记软件。推荐放在 `apps`，保留原位置也可以。
- **启用**：立即停止其他已登记的软件，确认退出后启动所选软件。
- **停止**：关闭对应软件及已登记的后台组件。
- **设置**：后台守护每 60 秒检查一次；操作系统服务需要管理员授权。

关闭窗口后在托盘继续运行，再次双击 EXE 可以唤回；右键托盘图标可退出管理器。

## 工程目录

```text
VPN Desk/
├─ development/          源码、图标、脚本和文档
│  ├─ src/               C# 源码
│  ├─ assets/            应用图标
│  ├─ scripts/           编译、打包、扫描和上传脚本
│  └─ docs/              截图、更新记录等
├─ apps/                 本机 VPN 软件
├─ data/                 本机配置与日志
├─ backups/              本机备份
├─ releases/             生成的发布包
└─ VPN Desk.exe          编译生成的启动程序
```

仓库保留完整工程结构。`apps` 只提交说明和 `.gitkeep`；`data`、`backups`、`releases` 只提交 `.gitkeep`。实际软件、配置、日志和编译产物不上传。

`data/settings.json` 保存已添加的 VPN、程序路径、后台服务和守护开关，请在本机保留。首次运行没有该文件也能打开，但软件列表为空。日志在 `data/logs`，配置备份在 `backups/configuration`。

## 编译

Windows 10 / 11，需要 .NET Framework 4.8，无第三方运行依赖。

```powershell
.\development\scripts\Build.ps1
.\development\scripts\Build.ps1 -Package
```

程序生成在根目录，发行包和完整工程源码包生成在 `releases`。旧程序被占用时，新版暂存 `backups/pending`；退出托盘中的管理器后重新编译即可替换。

修改图标只需替换 `development/assets/VpnDesk.png`（正方形，至少 256 × 256），编译时自动同步 EXE、侧栏、窗口和托盘图标。

从工程根目录运行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\development\scripts\Upload.ps1`，可编译打包、提交改动并推送当前分支到 origin。加上 `-CheckOnly` 可仅做本地检查。

## 管理范围

只管理已登记的进程和服务；进程运行不代表 VPN 已连接。退出失败会中断切换。从其他位置打开的软件可能持续到下一轮守护检查。

进程按完整路径核实，服务按所属目录或已识别的独立安装位置核实。清理手动代理前核实端口归属；TUN、DNS 和路由仍由客户端负责。安装了服务的软件请使用原安装器迁移。

## 许可

[MIT](LICENSE)。仅分发管理器，不分发第三方 VPN 软件、账号或订阅。
