# GPT Degrade Check (ChatGPT desktop)

Reads the `proofofwork.difficulty` value that `/backend-api/sentinel/chat-requirements` returns when the Windows ChatGPT app sends a message, and uses it to estimate whether your account / IP is under risk control and may be getting a degraded model.

## Usage
1. Run `GptDegradeCheck.exe`. It only needs .NET Framework 4.8, which ships with current Windows 10/11.
2. If you use a proxy such as Clash, the system proxy is detected automatically and used as the upstream proxy (you can change it in Settings). Leave it empty in TUN mode.
3. On the **Dashboard**, click **Start check**. The program closes ChatGPT and restarts it with monitoring arguments.
4. Send a message in ChatGPT. The result appears on the Dashboard and is also appended to `history.csv` next to the exe.
5. When you are done, click **Stop**, then reopen ChatGPT normally to restore its usual networking.

The interface is in English by default. To use Chinese, choose it under **Settings → Language** and restart the program.

## Capture methods (both enabled by default)
- **Local proxy**: ChatGPT is started with `--proxy-server` pointing to this program at 127.0.0.1:18889. Only connections to chatgpt.com / openai.com are decrypted (using `--ignore-certificate-errors`; no certificate is installed). Everything else is forwarded untouched. **If an upstream proxy (such as Clash) is set, all traffic is forwarded to it, so your proxy node is still used.**
- **Debug port**: reads network responses over the DevTools protocol through `--remote-debugging-port`, attaching to iframes and workers automatically. Connections to the local port always bypass the system proxy, so Clash does not interfere.

The program also temporarily sets the WebView2 browser arguments, for ChatGPT builds based on WebView2. It uses the WebView2 policy, or a user environment variable if the policy cannot be written, and removes the setting about 20 seconds after launch.

## Risk levels (community rule of thumb, not official)
| Digits left after removing `0x` and leading zeros | Example | Verdict |
|---|---|---|
| ≥5 | 0x0fffff, 0x20000 | Very low risk, normal |
| 4 | 0x1000 ~ 0xffff | Low risk |
| 3 | 0x100 ~ 0xfff | Medium risk, possibly degraded |
| ≤2 | 0xff and below | High risk, likely degraded |

## Troubleshooting
The **Log** page shows whether ChatGPT is Electron or WebView2, the system proxy address, whether the launch arguments took effect, and whether the local proxy decrypted traffic successfully. If nothing is captured, click **Copy full log** and include it in your report.

## Notes
- While monitoring, ChatGPT ignores certificate errors and has a local debug port open. Run it this way only while checking, and restart ChatGPT afterwards.
- Newer ChatGPT builds share one app with Codex (Store package `OpenAI.Codex`), so starting a check restarts both.
- Newer builds use the `chat-requirements/prepare` endpoint. **Active check** needs ChatGPT to be signed in and fully loaded. If it returns nothing, try again shortly or send a message in ChatGPT.

## Build
Run `dotnet build -c Release` in `src` (targets net48).

## Author
[Henry217](https://github.com/Henry217)
