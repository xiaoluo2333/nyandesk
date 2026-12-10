NyanDesk 安装包
================

安装 MSI 需要管理员权限。安装内容：

  %ProgramFiles%\NyanDesk\desktop\NyanDesk.Desktop.exe
  %ProgramFiles%\NyanDesk\service\NyanDesk.Service.exe
  Windows 服务 "NyanDesk"（LocalSystem，自动启动）
  nyandesk:// 与 xlrd:// 协议注册
  开始菜单快捷方式

安装：

  msiexec /i "NyanDesk-<version>.msi" /qn

卸载：

  设置 > 应用 > 已安装的应用 > NyanDesk > 卸载
  或：
  msiexec /x "NyanDesk-<version>.msi" /qn

卸载会停止并删除 NyanDesk 服务、程序文件、开始菜单快捷方式与协议注册。
设备身份与服务器密钥保存在 %ProgramData%\NyanDesk，默认保留以便重装后继续使用；
如需彻底清除，请在卸载后手动删除该目录。

数据与日志：
  %ProgramData%\NyanDesk\device-identity.bin   DPAPI 加密的设备私钥
  %ProgramData%\NyanDesk\server-login.bin      DPAPI 加密的服务器密钥
  %LocalAppData%\NyanDesk\logs\                仅本地崩溃诊断，不含密钥

源码许可：Apache-2.0。第三方组件声明见 THIRD_PARTY_NOTICES.md。
