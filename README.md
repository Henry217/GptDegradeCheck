# GPT 降智检测（ChatGPT 桌面版）

检测 Windows 版 ChatGPT 发消息时 `/backend-api/sentinel/chat-requirements` 返回的 `proofofwork.difficulty`，据此判断账号/IP 是否被风控降智。

## 用法
1. 双击 `GptDegradeCheck.exe`（只需要 Win10/11 自带的 .NET Framework 4.8）。
2. 开着 Clash 等代理时，程序会自动读取系统代理作为“上游代理”（设置页可改）。TUN 模式下留空即可。
3. 在“安全概览”点 **开始检测**。程序会关闭 ChatGPT，然后带上监听参数重新启动。
4. 在 ChatGPT 里发一条消息，结果会显示在概览页，同时写入同目录的 `history.csv`。
5. 检测完点“停止监听”，再正常重开一次 ChatGPT，网络就恢复原样。

## 两种抓包引擎（默认同时启用）
- **本地代理**：ChatGPT 通过 `--proxy-server` 走本程序的 127.0.0.1:18889。只有 chatgpt.com / openai.com 的连接会被解密读取（配合 `--ignore-certificate-errors`，不安装任何证书），其它流量原样转发。**所有流量最后都转发给上游代理（Clash），所以仍然走你的代理节点。**
- **调试端口**：通过 `--remote-debugging-port` 用 DevTools 协议读取网络响应，自动附加 iframe 和 Worker。本机连接强制不走系统代理，Clash 不会干扰。

另外，如果 ChatGPT 是 WebView2 架构，程序会临时写入 WebView2 启动参数策略，启动 20 秒后自动清除。

## 判定规则（社区经验，非官方）
| 去掉 0x 和前导 0 后的位数 | 例子 | 判定 |
|---|---|---|
| ≥5 | 0x0fffff、0x20000 | 极低风险，正常 |
| 4 | 0x1000 ~ 0xffff | 低风险 |
| 3 | 0x100 ~ 0xfff | 中风险，可能降智 |
| ≤2 | 0xff 及以下 | 高风险，大概率降智 |

## 排查
“运行日志”页会显示：ChatGPT 是 Electron 还是 WebView2、系统代理地址、启动参数是否生效、本地代理是否解密成功。抓不到的时候，点“复制全部日志”发过来就行。

## 注意
- 监听期间 ChatGPT 会忽略证书错误，并且开着本机调试端口。只建议在检测时这样运行，检测完重启 ChatGPT 即可恢复。

## 编译
`dotnet build -c Release`（目标 net48）。
