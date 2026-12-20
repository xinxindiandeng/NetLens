/* 声明式面板（v3.6）：三通道共 60+ 个工具入口，差异主要是「内容」而不是「结构」，
 * 所以只描述 intro / cols / rows / note / acts，由 specPanel 统一渲染，
 * 避免为每个面板复制一份 HTML（对应架构 §26.3 W1 面板注册 + 描述符渲染）。
 * 参考：网卡 = Wireshark / easytshark；应用 = FatbeansCreater（配置项名对齐）；
 *      Web = Reqable + Fatbeans。原型数据为示意值，真实实现由服务层提供（见 §26.5）。 */
function specPanel(def){
  const sp = PANEL_SPECS[def.id] || {};
  const cols = sp.cols || [];
  const rows = (sp.rows || []).map(r => '<tr>' + r.map((c, i) =>
    '<td' + (i ? ' class="mono"' : '') + '>' + esc(String(c)) + '</td>').join('') + '</tr>').join('');
  return '<h4 class="dp-title">' + esc(def.title) + (sp.tag ? '<span class="tag">' + esc(sp.tag) + '</span>' : '') + '</h4>'
    + '<p class="dp-hint">' + esc(sp.intro || '') + '</p>'
    + (cols.length ? '<table class="tiny-table"><thead><tr>' + cols.map((c, i) =>
        '<th' + (i ? ' style="width:76px"' : '') + '>' + esc(c) + '</th>').join('') + '</tr></thead><tbody>' + rows + '</tbody></table>' : '')
    + (sp.note ? '<div class="note-strip">' + esc(sp.note) + '</div>' : '')
    + (sp.acts && sp.acts.length ? '<div class="dp-actions">' + sp.acts.join('') + '</div>' : '');
}
const ACT_PICKER = '<button class="btn primary" data-act="open-picker">选择应用…</button>';

const PANEL_SPECS = {
  /* ===================== 网卡通道（Wireshark / easytshark） ===================== */
  conv: {
    tag:'5 元组', intro:'按会话（源/目的 IP + 端口 + 协议）聚合，展开即是一条 TCP/UDP 流；与「端点统计」互补：端点看总量，会话看谁和谁在说话。',
    cols:['会话','协议','包','字节','时长'],
    rows:[
      ['10.0.2.15:52184 ↔ 142.250.72.14:443','TCP','6','4.1 KB','1.28 s'],
      ['10.0.2.15:52190 ↔ 20.189.173.14:443','TCP','4','2.6 KB','0.74 s'],
      ['10.0.2.15:53 ↔ 10.0.2.3:53','UDP','12','1.1 KB','2.90 s'],
      ['fe80::1c9d ↔ ff02::fb','UDP','3','420 B','0.15 s']
    ],
    note:'排序默认按字节降序；点击行把过滤器设为该会话（等价 Wireshark「作为过滤器应用」）。'
  },
  resolve: {
    tag:'只影响显示', intro:'名称解析表：DNS 反查、ARP/NDP、hosts 与自定义映射合并展示；解析失败保留 IP，不阻塞列表渲染。',
    cols:['地址','解析结果','来源'],
    rows:[
      ['142.250.72.14','www.google.com','DNS 反查'],
      ['20.189.173.14','cn.bing.com','DNS 反查'],
      ['10.0.2.3','dns.lan','DHCP 下发'],
      ['10.0.2.15','localhost','本机'],
      ['ff02::fb','—','组播，不解析']
    ],
    note:'解析结果仅参与显示与搜索，不写回包、不改序号；关闭后立刻回到纯 IP 视图。'
  },
  iograph: {
    tag:'1 s 粒度', intro:'吞吐与包速率曲线（服务层按 1 s 聚合，UI 只画点）。用于快速判断突发、丢包与重传是否与某次操作相关。',
    cols:['时间','字节/s','包/s','重传'],
    rows:[['21:04:58','312 KB','182','0'],['21:04:59','1.42 MB','861','2'],['21:05:00','806 KB','402','1'],['21:05:01','96 KB','58','0']],
    note:'重传由序列号 + ACK 判定，不做启发式猜测；采样窗口在抓包配置里统一设置。',
    acts:['<button class="btn" data-act="panel" data-value="expert">看专家信息</button>']
  },
  protodist: {
    tag:'分层', intro:'按链路 / 网络 / 传输 / 应用四层统计协议占比，回答「这条链路上到底跑的是什么」，而不是只看 HTTP。',
    cols:['层','协议','包','占比'],
    rows:[
      ['应用','TLS 1.3','14','25.9%'],['应用','DNS','12','22.2%'],['应用','HTTP/1.1','9','16.7%'],
      ['传输','TCP','38','70.4%'],['传输','UDP','16','29.6%'],['网络','IPv4 / IPv6','48 / 6','88.9% / 11.1%']
    ]
  },
  follow: {
    tag:'只读重组', intro:'追踪一条流：按 TCP 序号重组后的文本 / Hex 视图，用于看完整请求响应而不是逐包读。',
    cols:['方向','内容'],
    rows:[
      ['→','GET /gen_204?atyp=i HTTP/1.1  Host: www.google.com'],
      ['→','User-Agent: Mozilla/5.0 … Accept-Encoding: gzip'],
      ['←','HTTP/1.1 204 No Content  Date: …  Server: gws'],
      ['←','（无正文）']
    ],
    note:'流重组在只读缓冲区完成，缺失段会显式标注«gap»，不会把不连续数据拼在一起。'
  },
  editpkt: {
    tag:'校验后发送', intro:'编辑单个字段并重新发送：只允许改长度已知的定长字段与载荷，提交前统一重算校验和。',
    cols:['字段','当前值','改为','校验'],
    rows:[['IP.TTL','64','128','ok'],['TCP.Window','64240','65535','ok'],['Payload','12 B','18 B','长度需同步 Content-Length']],
    note:'校验失败只提示、不发送（与拦截器共用同一套校验器）；原始包始终保留在会话里。'
  },
  dedup: {
    tag:'重传', intro:'标记重复与重传包、给包加颜色/备注；去重只影响显示，导出仍保留原始包序。',
    cols:['包','类型','依据','动作'],
    rows:[['#1039','重传','同序号 + 同长度','标灰'],['#1044','重复 ACK','窗口未推进','折叠'],['#1050','乱序','序号跳跃','保留']],
    acts:['<button class="btn" data-act="toast" data-msg="已隐藏重传显示（原始包仍在会话中，导出不受影响）">隐藏重传</button>']
  },
  replay: {
    tag:'发送方案', intro:'批量重放：选中若干包组成方案，设置循环模式 / 次数 / 间隔抖动，逐条或并发发送。与 Fatbeans 的发送方案（SendNumber / SendIntervalMin-Max）语义一致。',
    cols:['方案','循环','次数','间隔','包'],
    rows:[['默认方案','单次','1','—','3'],['压测方案','循环','100','100–200 ms','5'],['慢速回放','循环','—','1000 ms','2']],
    note:'间隔为随机区间（含抖动），避免固定节奏被服务端风控识别；发送前可选「先清空会话」。'
  },
  geo: {
    tag:'本地库', intro:'地址归属与地理位置：GeoIP / ASN 库只读加载，离线可用；内网段单独标注，不外发查询。',
    cols:['地址','归属','国家/地区'],
    rows:[['142.250.72.14','Google LLC / AS15169','US'],['20.189.173.14','Microsoft / AS8075','HK'],['10.0.2.15','内网','—']],
    note:'库文件哈希与版本记录在配置中心；更新走离线包，不联网拉取。'
  },
  nicca: {
    tag:'TLS', intro:'证书与解密：展示本会话握手到的证书链与解密状态；解密只支持导入私钥 / SSLKEYLOGFILE，不做中间人劫持。',
    cols:['会话','TLS','证书 CN','解密'],
    rows:[['142.250.72.14:443','TLS 1.3','*.google.com','keylog 命中'],['20.189.173.14:443','TLS 1.2','*.bing.com','未解密']],
    acts:['<button class="btn" data-act="open-dialog" data-dialog="config">配置密钥</button>']
  },
  pcap: {
    tag:'落盘', intro:'存储与导出：会话可写 pcapng（含元数据）或 pcap（兼容），支持环形文件与磁盘上限；导出范围可限定过滤结果。',
    cols:['格式','目标','大小','状态'],
    rows:[['pcapng','netlens-2118.pcapng','4.2 MB','写入中'],['pcap','netlens-2118.pcap','3.8 MB','待导出'],['JSON','—','—','仅元数据 + 解析结果']],
    note:'环形文件达到上限后按会话滚动覆盖，先写 header 再落盘，断电不产生半包。'
  },
  pcapfile: {
    tag:'离线', intro:'文件与命令行：合并 / 分割 / 截断已有抓包文件，或把当前过滤条件导出为 tshark 命令；外部工具只调用用户自装版本，不随包分发。',
    cols:['操作','输入','输出','等价命令'],
    rows:[['合并','a.pcapng + b.pcapng','merged.pcapng','mergecap -w'],['分割','big.pcapng','part-%03d.pcap','editcap -c 10000'],['信息','a.pcapng','—','capinfos a.pcapng'],['过滤导出','当前会话','filtered.pcapng','tshark -r … -Y … -w …']],
    note:'所有命令在执行前展示完整命令行，用户确认后才运行（§22 外部工具边界）。'
  },
  lua: {
    tag:'脚本', intro:'插件与脚本：Lua 解析器 / 自定义列 / 统计插件；脚本在独立 Worker 中运行，超时与异常只影响该插件。',
    cols:['插件','类型','状态','耗时'],
    rows:[['http2-parser','Lua 解析','启用','0.4 ms'],['tcp-reassemble','C 插件','启用','1.2 ms'],['my-column.lua','自定义列','停用','—']],
    note:'插件只读包、不可发网络请求；写回必须走「改写草案」通道（§14）。'
  },

  /* ===================== 应用通道（FatbeansCreater） ===================== */
  applist: {
    tag:'按 PID 归属', intro:'应用与进程：运行实例 / 应用身份 / 子进程三层视图，显示每个应用的包数、归属强度与 PID 命中率；选择后即成为本通道抓包范围。',
    cols:['应用','进程','包','归属'],
    rows:[['Chrome','chrome.exe ×6','6','Exact 100%'],['微信','WeChat.exe ×2','2','Exact 100%'],['钉钉','DingTalk.exe ×3','1','High 82%'],['终端','WindowsTerminal.exe','0','—']],
    acts:[ACT_PICKER, '<button class="btn" data-act="page" data-value="diag">归属诊断</button>'],
    note:'归属基于 WinDivert FLOW/SOCKET 事件的 PID（NETWORK 层本身不带 PID），未知包有界等待后异步回填。'
  },
  listfilter: {
    tag:'Fatbeans ListFilter', intro:'列表过滤：按进程 ID / 进程名 / 源IP / 目标IP / 源端口 / 目标端口 / URL / 请求头 / 请求体 / 响应头 / 响应体筛选，且每项都可「排除」。',
    cols:['字段','条件','值','类型'],
    rows:[['进程名','等于','WeChat.exe','包含'],['目标 IP','等于','127.0.0.1','包含'],['URL','正则','/cgi-bin/','包含'],['进程 ID','等于','4 / 892','排除'],['响应体','包含','"code":0','排除']],
    note:'包含与排除同时生效时先包含后排除；条件组支持 AND/OR（与拦截规则共用 FilterGroup 结构）。'
  },
  appstats: {
    tag:'应用维度', intro:'应用流量视角的统计：哪个应用占了多少带宽、主要在跟谁通信，用于定位「谁在偷跑流量」。',
    cols:['应用','包','字节','占比'],
    rows:[['Chrome','6','4.6 KB','38.4%'],['微信','2','2.1 KB','17.5%'],['钉钉','1','1.4 KB','11.7%'],['终端','0','0 B','0%']],
    acts:['<button class="btn" data-act="panel" data-value="apptime">看时序</button>']
  },
  apptime: {
    tag:'耗时', intro:'时序与耗时：按请求 → 响应居中展示，标出 DNS / 连接 / 首字节 / 下载四段耗时，快速找慢在谁身上。',
    cols:['请求','DNS','连接','首字节','下载'],
    rows:[['POST /cgi-bin/mmwebwx-bin/webwxsendmsg','1 ms','3 ms','42 ms','8 ms'],['GET /api/dingtalk/status','0 ms','2 ms','18 ms','4 ms']],
    note:'跨时钟源按 CaptureSequence 排序，不用墙上时间排序（§21 顺序保证）。'
  },
  scheme: {
    tag:'SenderScheme', intro:'发送方案：把选中的包组织成方案（循环模式 / 次数 / 间隔区间 / 是否包含响应等待），可导出给团队复用。',
    cols:['方案','循环','次数','间隔','选中包'],
    rows:[['默认方案','单次','1','—','0'],['登录压测','循环','50','150–150 ms','4'],['登录压测（含等待响应）','循环','50','150–150 ms + 等响应','4']],
    acts:['<button class="btn primary" data-act="panel" data-value="appsend">去发送</button>']
  },
  proxy2: {
    tag:'ProxyLevel2', intro:'二级代理：本机代理再经上游（SOCKS5 / HTTP）转发，用于抓「必须走公司代理」的应用；绕过列表与作用域单独配置。',
    cols:['项目','值'],
    rows:[['SOCKS5 监听', PROXY_CFG.socks5],['HTTP 监听', PROXY_CFG.http],['上游', PROXY_CFG.upstream ? PROXY_CFG.upstreamAddr : '直连'],['绕过', PROXY_CFG.bypass]],
    acts:['<button class="btn" data-act="open-dialog" data-dialog="proxy">代理设置</button>']
  },
  codec: {
    tag:'9 个内置', intro:'编解码插件：请求/响应体按插件链解码（AES / DES / RC4 / XXTEA / XOR / Protobuf / BSON / AMF / FlatBuffers），链式可叠加，解码只作用于显示副本。',
    cols:['插件','方向','状态','命中'],
    rows:[['AES','响应体','启用','12'],['DES','请求体','停用','0'],['RC4','响应体','停用','0'],['XOR','请求体','启用','3'],['Protobuf','双向','启用','8'],['BSON / AMF / FlatBuffers','双向','停用','0']],
    note:'插件参数（key / iv / 模式）存在插件配置里，导出分享时可选择是否携带密钥。'
  },
  publish: {
    tag:'创客', intro:'打包与授权：把本次的拦截 / 改写 / 回复规则导出为独立应用（加密打包），可选卡密、机器码、时限授权；核心逻辑不下发。',
    cols:['项目','说明','状态'],
    rows:[['规则包','拦截 2 · 改写 0 · 回复 1','已选'],['加密','配置加密 + 规则签名','开'],['授权模式','卡密 / 机器码 / 时限','卡密'],['中控','授权下发与回收','未连接']],
    note:'打包产物只含规则与运行时，不含抓包驱动；授权校验失败时按「只读演示」降级，不直接退出。'
  },

  /* ===================== Web 通道（Reqable + Fatbeans） ===================== */
  websess: {
    tag:'按域名', intro:'会话分类：按域名 / 路径 / 状态码 / 协议（HTTP/1.1、HTTP/2、WS、SSE、gRPC）分组，先看「哪个接口在拖慢页面」。',
    cols:['分组','协议','请求','失败','平均耗时'],
    rows:[['www.google.com','HTTP/2','3','0','86 ms'],['cn.bing.com','HTTP/2','2','0','124 ms'],['ws://127.0.0.1:8888/ws','WS','1','0','—'],['127.0.0.1:8888/events','SSE','1','0','—']],
    note:'分类是视图，不是过滤器：切换分组不改变抓包，也不清空会话。'
  },
  webfilter: {
    tag:'URL 优先', intro:'过滤器：URL / 方法 / 状态码 / 响应时间 / MIME / 来源应用组合筛选，支持正则与「排除」，规则可保存为常用视图。',
    cols:['字段','条件','值'],
    rows:[['URL','正则','/api/'],['状态码','≥','400'],['响应时间','>','500 ms'],['MIME','包含','application/json'],['域名','排除','*.doubleclick.net']],
    note:'过滤只影响列表与导出范围；断点与改写规则命中不受过滤影响（避免「看不见却仍被改」）。'
  },
  webws: {
    tag:'WS / SSE', intro:'WS 与 SSE 流：按连接展示帧/事件数、方向与心跳，可展开看单帧内容；SSE 事件按 id / event / data 拆分。',
    cols:['连接','协议','帧/事件','心跳','状态'],
    rows:[['127.0.0.1:8888/ws','WS','18','30 s','open'],['127.0.0.1:8888/events','SSE','5','—','open']],
    note:'WS 帧按 opcode 区分文本/二进制/ping/pong；二进制帧自动尝试 protobuf/msgpack 只读预览。'
  },
  waterfall: {
    tag:'瀑布', intro:'时间线与瀑布：请求按开始时间排布，分段显示 DNS / 连接 / TLS / TTFB / 内容下载，一眼看出串行还是并行。',
    cols:['请求','开始','TTFB','完成','分段'],
    rows:[['GET /','0 ms','42 ms','210 ms','DNS 1 · TCP 3 · TLS 38 · TTFB 42 · 下载 126'],['GET /api/user','210 ms','238 ms','262 ms','复用连接 · TTFB 28 · 下载 24']],
    note:'复用连接时 DNS/TCP/TLS 段为 0；HTTP/2 多路复用按 stream 并行展示。'
  },
  webstats: {
    tag:'状态分布', intro:'状态与耗时统计：状态码分布、P95 耗时、失败原因（连接失败 / 超时 / 证书 / 5xx），用于回归对比。',
    cols:['指标','值','说明'],
    rows:[['2xx','5','正常'],['3xx','1','重定向'],['4xx / 5xx','0 / 0','无失败'],['P95 耗时','262 ms','含 TLS'],['连接失败','0','—']],
    acts:['<button class="btn" data-act="panel" data-value="waterfall">看瀑布</button>']
  },
  collection: {
    tag:'集合', intro:'集合与环境：把请求按集合（文件夹）组织，环境变量切换 baseUrl / token；发送与 Mock 共用同一份变量。',
    cols:['集合','请求数','当前环境','变量'],
    rows:[['登录排查','4','test','baseUrl, token'],['订单回归','12','staging','baseUrl, token, tenant'],['临时','1','—','—']],
    note:'环境变量里的 token 默认打码显示，导出集合时可选择剔除敏感值。'
  },
  mockserver: {
    tag:'本地服务', intro:'Mock 服务器：按路径 + 方法返回本地响应（支持延迟、状态码、动态占位符），用于前端在后端未就绪时联调。',
    cols:['规则','路径','响应','延迟'],
    rows:[['用户信息','GET /api/user','200 application/json','0 ms'],['下单失败分支','POST /api/order','500 {"code":5001}','120 ms'],['慢接口','GET /api/slow','200','2000 ms']],
    note:'Mock 与「Mock 回复」（单包级）区别：前者是独立监听端口，后者只对已抓到的请求返回。'
  },
  upstream: {
    tag:'上游', intro:'上游与代理：监听地址、上游代理、绕过列表、系统代理接管与作用域（仅浏览器 / 全系统 / 指定应用）。',
    cols:['项目','值'],
    rows:[['监听', WEB_CFG.listen],['HTTPS 解密', WEB_CFG.httpsDecrypt ? '开' : '关'],['上游', PROXY_CFG.upstream ? PROXY_CFG.upstreamAddr : '直连'],['作用域', WEB_CFG.scope],['绕过', PROXY_CFG.bypass]],
    acts:['<button class="btn" data-act="open-dialog" data-dialog="proxy">代理设置</button>']
  },
  webca: {
    tag:'证书', intro:'证书与 HTTPS：根证书状态、已安装目标、被解密域名清单；未信任时明确提示「只能看到 CONNECT 隧道」而不是空白。',
    cols:['项目','值','说明'],
    rows:[['根证书', WEB_CFG.ca, '需系统级信任后才可解密'],['HTTPS 解密', WEB_CFG.httpsDecrypt ? '开' : '关', '按域名可单独排除'],['已解密域名','2','google.com · bing.com'],['失败原因','—','证书未信任 / 客户端固定证书']],
    acts:['<button class="btn" data-act="web-toggle" data-value="https">切换 HTTPS 解密</button>']
  },
  webexport: {
    tag:'HAR / curl', intro:'导入导出：导出 HAR（通用）、curl 命令、Postman/OpenAPI；导入 HAR 可回放分析，导出范围跟随当前过滤。',
    cols:['格式','用途','范围'],
    rows:[['HAR 1.2','通用抓包格式，可导入浏览器 DevTools','当前过滤'],['curl','单条请求命令行','选中请求'],['OpenAPI 3.0','由已抓接口生成草稿','按域名'],['Postman 集合','团队共享','按集合']],
    note:'导出默认剔除 Cookie / Authorization 明文，勾选「包含敏感信息」才写入。'
  },
  codegen: {
    tag:'代码', intro:'代码生成：把选中的请求生成为 curl / Python requests / JS fetch / Go http，自动带上当前环境变量与 headers。',
    cols:['语言','产物','备注'],
    rows:[['curl','命令行','带 -H 与 --data-raw'],['Python','requests 片段','自动 requests.Session'],['JavaScript','fetch','可选 async/await'],['Go','net/http','含超时设置']],
    note:'生成结果与「HTTP 发送/API 测试」共用同一份请求模型，改一处两边同步。'
  }
};
