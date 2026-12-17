# 参与贡献

欢迎提交软件兼容性改进和界面修复。

提交前运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\development\scripts\Build.ps1 -Package`，确认能正常编译打包，并说明已验证的操作。

新增软件自动识别规则只登记明确的相对可执行文件路径。不要通过进程名批量结束进程，不要扫描或上传用户的订阅、密码、流量和账号信息。不要将 `data`、`apps` 或软件本身的安装文件提交到仓库。

反馈问题时请提供 Windows 版本、管理器版本、操作步骤和脱敏后的错误消息。配置和截图中的本地用户名、参数、订阅链接需先移除。
