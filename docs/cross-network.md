# 跨网络配对

两端可以处于不同网络。Windows 主机主动连接 HTTPS 配对服务并取得一次性码。控制端向同一服务提交配对码，配对服务交换 WebRTC 连接信息。WebRTC 优先选择可达的直连路径。若两端的网络无法直连，可以通过 TURN 转发加密后的画面和输入。

配对服务只交换连接信息，不接收画面或按键。自建服务负责可信地向两端传递会话信息，应部署在两端信任的 HTTPS 地址上。一次性码在几分钟内有效，使用后不能再次配对。跨网会话断开后，从主机取新码再连接。主机密钥仅用于注册 Windows 主机，手机只需要配对码。

## 本机演练

在包含编译产物的目录开启 PowerShell，启动配对服务。

```powershell
$env:REMOTE_INPUT_ENROLLMENT_KEY = 'local-dev-only-change-this-value'
.\remote-input-rendezvous.exe --dev-loopback --listen 127.0.0.1:8770
```

打开同目录的 `remote-input.exe`，选择 **跨网配对**，勾选演练，服务地址填 `http://127.0.0.1:8770`，主机登记密钥填上述值。也可在另一窗口使用命令行启动主机。

```powershell
$env:REMOTE_INPUT_ENROLLMENT_KEY = 'local-dev-only-change-this-value'
.\remote-input-host.exe --relay http://127.0.0.1:8770 --dry-run --test-pattern
```

在同一台电脑的浏览器打开控制页面，输入新码。这个演练使用回环地址，手机无法访问该地址。要从手机同网实测，可使用启动器的 **局域网**。要从手机异地实测，部署下面的公网服务。

## 公网部署

1. 在服务器上用 Go 1.24 或更新版本，从 `lan-host` 构建 `go build -o remote-input-rendezvous ./cmd/rendezvous`。准备一个 HTTPS 域名。
2. 给配对服务配置随机生成的 `REMOTE_INPUT_ENROLLMENT_KEY`。用独立生成的 `REMOTE_INPUT_TURN_SECRET` 配置 TURN 临时凭据。两项均至少 24 个可打印的非空格字符，只通过服务环境配置。
3. 配置 coturn 的 `use-auth-secret`、`static-auth-secret` 和 `realm`。`static-auth-secret` 与配对服务的 `REMOTE_INPUT_TURN_SECRET` 一致。开放配置所需的 TURN 端口和 UDP 转发端口范围，禁用内网及保留地址作为转发目标，限制分配数量和带宽。[coturn 配置说明](https://github.com/coturn/coturn/wiki/turnserver)
4. 用受信任的 TLS 证书启动 HTTPS 服务。域名、证书路径和 TURN 地址需要换成部署时的值。

   ```sh
   ./remote-input-rendezvous --listen 0.0.0.0:443 \
     --origin https://pair.example.com \
     --tls-cert /etc/remote-input/fullchain.pem --tls-key /etc/remote-input/key.pem \
     --stun-urls stun:turn.example.com:3478 \
     --turn-urls 'turn:turn.example.com:3478?transport=udp,turns:turn.example.com:5349?transport=tcp'
   ```

   如果已有 TLS 反向代理，也可用 `--behind-proxy --listen 127.0.0.1:8770 --origin https://pair.example.com`。代理需保留请求的 Host，并给配对请求至少 30 秒的响应时间。
5. 在 Windows 启动器选择 **跨网配对**，输入服务地址及主机登记密钥。手机用 Chrome 打开该 HTTPS 地址，用菜单安装或添加到主屏幕，再输入一次性码。可让电脑使用原网络、手机切换到移动数据，验证异地连接。

TURN 可作为直连失败时的备选。实际可达性取决于双方网络与部署的 TURN 端口。当前配对服务保存在进程内，适合单实例自建。生产版宜先验证直连和 TURN 各一条路径，再交给其他设备使用。
