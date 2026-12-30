# Privacy policy · 星渡隐私政策与卸载说明

适用于 AstraFerry Windows、浏览器和 Android 客户端。只在你有权管理的设备上使用，并事先征得受影响人员同意。便携版直接解压使用，启用可选功能前请阅读下列说明。

## 数据和去向

- **手柄与体感（1.6.0 预览）**　两项默认关闭。已配对 Android 在前台按需读取系统分发的手柄事件与手机陀螺仪。蓝牙配对由系统完成。浏览器按自身权限提供数据。手柄按键、摇杆和扳机值，或体感换算后的相对鼠标位移、右摇杆值，经当前控制连接发送到电脑。原始角速度与校准偏移留在控制端内存，设备名和蓝牙地址不进入手柄数据包。失焦、退后台或结束会话会停止转发。虚拟手柄可被电脑上其他应用读取。星渡不会安装或卸载 ViGEmBus。

- **桌面与控制。** 配对后，电脑向控制端传输所选桌面画面及可选的系统音频，手机或浏览器向电脑发送按键、鼠标、输入文本和控制命令。锁屏和 UAC 画面可能包含敏感信息。隐私屏只遮挡本机显示，不会对远端隐藏内容。电脑端可停止主机、撤销设备，按实体 Esc 可退出隐私屏。不要公开配对码、二维码、日志或组网密钥。
- **局域网。** 临时浏览器连接默认可使用 HTTP，限可信网络。扫码绑定的手机端会验证电脑证书公钥。项目没有自营的集中式流量服务器、广告或分析账户。连接其他设备会向对端暴露网络地址。
- **可选异地组网。** EasyTier 需要虚拟网卡或 Android VPN。预设节点为 `183.230.36.171:11010` 与 `easytier.weiai.org.cn:11010`。节点、NAT 探测和中继运营方可能看到网络地址、连接时间、流量大小等信息。第三方节点不由星渡运营，无法保证其日志保留期限。可改用自己的节点，或不启用组网，仅用局域网。自建配对、STUN 和 TURN 服务也会处理地址和连接信息，配对服务处理会话信令。请向你选择的运营者确认其政策。
- **公共节点能看到我的屏幕吗？** 看不到。配对后，手机和电脑之间的画面、声音、键鼠操作用 [WebRTC 加密传输](https://www.rfc-editor.org/rfc/rfc8827.html#section-6.5)。公共节点即使帮你转发数据，也看不到画面、听不到声音、读不到按键。请只给你信任的设备配对，配对的设备可以看到画面。
- **这台电脑会记住什么？** Windows 首次使用星渡已知的 EasyTier 公共节点时会提示。选择「继续启动」后，只把确认过的协议、主机和端口记在 `%LOCALAPPDATA%\RemoteInput\mesh-public-peers.cfg`。取消不会记住新节点。退出启动器后删除这个文件即可重置提醒。其他地址按自定义节点处理，不弹这条提示，请自行核实运营方。系统权限提示不变。
- **可选下载。** 组件管理按用户操作联系 GitHub、Gyan 或所选 HTTPS 镜像，服务商可见 IP、请求路径和时间。可取消并选择已有程序。第三方信息见 [GitHub 隐私声明](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement)、[EasyTier](https://github.com/EasyTier/EasyTier)、[Gyan FFmpeg](https://www.gyan.dev/ffmpeg/builds/) 和 [组件说明](THIRD_PARTY_NOTICES.md)。不信任某个服务时请勿使用。操作系统和浏览器也可能按各自设置检查证书、驱动或下载信誉。
- **脱敏自检。** 1.5.0 在本机生成自检结果，不自动上传。电脑复制版本、模式、状态代码和固定提示，Android 首页只复制类别码，控制页失败报告含平台、阶段、状态码和重试次数。主动复制后由系统剪贴板处理。连接中的详细性能诊断和原始运行日志是不同功能，分享前请检查。

- **本地保存。** Windows 用户目录 `%LOCALAPPDATA%\RemoteInput` 默认保存启动偏好、设备授权、组件和组网配置，`mesh.cfg` 含明文组网密钥。保护该目录，不要同步或分享。安装工具在 `%ProgramFiles%\RemoteInput` 下写入服务文件和安装日志。浏览器在本地保存布局、灵敏度等偏好。Android 用相机扫码，应用本地存储主机、组网信息和配对状态，设备凭据使用 Android Keystore 保护。演练输出和诊断日志可能含地址、路径、输入样例或其他敏感信息，分享前请脱敏。设置和授权可能持续保留，直到用户清除或撤销。

## 关闭和卸载

1. 先在电脑的「已配对设备」撤销授权，停止串流和组网。手机上的「忘记」仅移除本地状态。若组网密钥泄露，请更换密钥。
2. 删除 Windows 文件之前，在原启动器的「显示与登录」里关闭已启用的专用 Windows 登录并卸载系统服务。前者会关闭此功能启用的远程桌面并移除其专用规则。若安装了可选虚拟屏，恢复实体屏后在设备管理器中核实硬件 ID 为 `Root\MttVDD` 的显示适配器，仅卸载由本次安装且不再需要的设备。不要移除其他显示驱动。
3. 在高级防火墙中核实路径后删除本程序的 `Remote Input Host` 入站规则。若手动安装过源码中的本地 UIAccess 辅助程序，用对应版本的 `privacy-win/uninstall-uiaccess.ps1` 卸载。请勿移除其他程序共用的证书、网卡或组件。
4. 退出启动器，删除解压目录。按需清除本项目的配置、组件和日志。**不要整目录删除 RemoteInput**，其中可能另有发布密钥或仍在使用的服务。浏览器可清除该站点数据。Android 可停止 VPN、清除应用数据或卸载应用。

## English summary

Gamepad and gyro input are opt-in in the 1.6.0 preview. The OS handles Bluetooth pairing. The paired foreground app uses controller events and the phone gyroscope. The host receives gamepad values and relative movement or right stick adjustments. Raw angular velocity and calibration offsets stay in controller memory. Packets omit device names and Bluetooth addresses. Forwarding stops on focus loss, backgrounding or disconnect. Other Windows applications can read the virtual controller. AstraFerry leaves ViGEmBus installation and removal to the user.

Use only with authorization. The remote controller receives screen content and optional system audio and sends input and commands. Privacy mode hides the local display only. Temporary HTTP is intended for trusted networks. LAN mode avoids optional mesh services. Configured EasyTier peers, NAT traversal, rendezvous, relay and download providers can observe addresses, timing and traffic metadata. Their retention is outside the project's control. Choose your own endpoints or decline those features. See the providers and default endpoints above.

After pairing, WebRTC encrypts video, audio and controls between your devices. A public EasyTier peer forwarding this traffic cannot see the screen, hear the audio or read keystrokes. Paired devices can see your screen. Only pair devices you trust.

Windows asks once per known public EasyTier endpoint. Continue saves its scheme, host and port in `%LOCALAPPDATA%\RemoteInput\mesh-public-peers.cfg`. Cancel saves no new confirmation. Exit the launcher and delete this file to reset the prompts. Unlisted peers are treated as custom and skip the prompt. Verify their operators yourself. System permission requests still apply.

Connection checks run locally. A safe copy contains fixed categories, steps, status codes, retries or version and mode information. The system clipboard handles copies. Review detailed performance reports and raw logs separately before sharing.

Local preferences, device authorizations, logs and mesh configuration may persist until removed. The Windows mesh secret is stored in plain text in the user's profile. Revoke devices on the host, stop sessions and VPN, disable dedicated login and uninstall the optional service before removing the portable installation. Remove only this installation's firewall rule and optional virtual adapter. Clear associated settings, site data or app data as needed. Keep unrelated files and signing keys. For private reports see [Security](https://github.com/with-my-99-blood/AstraFerry/security).
