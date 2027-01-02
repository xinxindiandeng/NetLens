/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.24）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 声明式面板（v3.6）：三通道共 60+ 个工具入口，差异主要是「内容」而不是「结构」，
 * 所以只描述 intro / kpis / cols / rows / note / acts，由 specPanel 统一渲染，
 * 避免为每个面板复制一份 HTML（对应架构 §26.3 W1 面板注册 + 描述符渲染）。
 * v3.24：新增可选 kpis（顶部指标卡行，规范 §26.3.2 面板内容层次），并为原先只有一张表的
 * 面板补上可操作入口（acts）；内容确实多且复杂的 5 个弹窗面板（follow / editpkt / replay /
 * codegen / mockserver）改用专用渲染器（js/panels/panel-renderers.js）。
 * 参考：网卡 = Wireshark / easytshark；应用 = FatbeansCreater（配置项名对齐）；
 *      Web = Reqable + Fatbeans。原型数据为示意值，真实实现由服务层提供（见 §26.5）。 */
function specPanel(def){
  const sp = PANEL_SPECS[def.id] || {};
  const cols = sp.cols || [];
  const rows = (sp.rows || []).map(r => '<tr>' + r.map((c, i) =>
    '<td' + (i ? ' class="mono"' : '') + '>' + esc(String(c)) + '</td>').join('') + '</tr>').join('');
  return '<h4 class="dp-title">' + esc(def.title) + (sp.tag ? '<span class="tag">' + esc(sp.tag) + '</span>' : '') + '</h4>'
    + kpiRow(sp.kpis)                                        /* v3.24：顶部指标卡（可选，2–4 个） */
    + '<p class="dp-hint">' + esc(sp.intro || '') + '</p>'
    + (cols.length ? '<table class="tiny-table"><thead><tr>' + cols.map((c, i) =>
        '<th' + (i ? ' style="width:76px"' : '') + '>' + esc(c) + '</th>').join('') + '</tr></thead><tbody>' + rows + '</tbody></table>' : '')
    + (sp.note ? '<div class="note-strip">' + esc(sp.note) + '</div>' : '')
    + (sp.acts && sp.acts.length ? '<div class="dp-actions">' + sp.acts.join('') + '</div>' : '');
}
const ACT_PICKER = '<button class="btn primary" data-act="open-picker">选择应用…</button>';
const ACT_COPY = name => '<button class="btn" data-act="copy-panel-text" data-name="' + name + '">复制表格</button>';
const ACT_EXPORT = file => '<button class="btn" data-act="export-panel-text" data-file="' + file + '">导出</button>';
const ACT_OPEN = (id, label, primary) => '<button class="btn' + (primary ? ' primary' : '') + '" data-act="panel" data-value="' + id + '">' + label + '</button>';

const PANEL_SPECS = {
  /* ===================== 网卡通道（Wireshark / easytshark） ===================== */
  conv: {
    tag:'5 元组', kpis:[['会话', '4'], ['包', '25'], ['字节', '8.2 KB'], ['最长', '2.90 s']],
    intro:'按会话（源/目的 IP + 端口 + 协议）聚合，展开即是一条 TCP/UDP 流；与「端点统计」互补：端点看总量，会话看谁和谁在说话。',
    cols:['会话','协议','包','字节','时长'],
    rows:[
      ['10.0.2.15:52184 ↔ 142.250.72.14:443','TCP','6','4.1 KB','1.28 s'],
      ['10.0.2.15:52190 ↔ 20.189.173.14:443','TCP','4','2.6 KB','0.74 s'],
      ['10.0.2.15:53 ↔ 10.0.2.3:53','UDP','12','1.1 KB','2.90 s'],
      ['fe80::1c9d ↔ ff02::fb','UDP','3','420 B','0.15 s']
    ],
    note:'排序默认按字节降序；点击行把过滤器设为该会话（等价 Wireshark「作为过滤器应用」）。',
    acts:[ACT_OPEN('follow', '追踪流'), ACT_OPEN('endpoints', '端点统计')]
  },
  resolve: {
    tag:'只影响显示', kpis:[['已解析', '4 / 5'], ['来源', 'DNS · DHCP · 本机'], ['未解析', '1']],
    intro:'名称解析表：DNS 反查、ARP/NDP、hosts 与自定义映射合并展示；解析失败保留 IP，不阻塞列表渲染。',
    cols:['地址','解析结果','来源'],
    rows:[
      ['142.250.72.14','www.google.com','DNS 反查'],
      ['20.189.173.14','cn.bing.com','DNS 反查'],
      ['10.0.2.3','dns.lan','DHCP 下发'],
      ['10.0.2.15','localhost','本机'],
      ['ff02::fb','—','组播，不解析']
    ],
    note:'解析结果仅参与显示与搜索，不写回包、不改序号；关闭后立刻回到纯 IP 视图。',
    acts:[ACT_COPY('名称解析'), ACT_OPEN('endpoints', '端点统计')]
  },
  iograph: {
    tag:'1 s 粒度', kpis:[['峰值', '1.42 MB/s'], ['当前', '96 KB/s'], ['重传', '3'], ['粒度', '1 s']],
    intro:'吞吐与包速率曲线（服务层按 1 s 聚合，UI 只画点）。用于快速判断突发、丢包与重传是否与某次操作相关。',
    cols:['时间','字节/s','包/s','重传'],
    rows:[['21:04:58','312 KB','182','0'],['21:04:59','1.42 MB','861','2'],['21:05:00','806 KB','402','1'],['21:05:01','96 KB','58','0']],
    note:'重传由序列号 + ACK 判定，不做启发式猜测；采样窗口在抓包配置里统一设置。',
    acts:[ACT_OPEN('expert', '看专家信息'), ACT_OPEN('pcap', '存储与导出')]
  },
  protodist: {
    tag:'分层', kpis:[['包', '54'], ['应用协议', '3'], ['IPv6 占比', '11.1%']],
    intro:'按链路 / 网络 / 传输 / 应用四层统计协议占比，回答「这条链路上到底跑的是什么」，而不是只看 HTTP。',
    cols:['层','协议','包','占比'],
    rows:[
      ['应用','TLS 1.3','14','25.9%'],['应用','DNS','12','22.2%'],['应用','HTTP/1.1','9','16.7%'],
      ['传输','TCP','38','70.4%'],['传输','UDP','16','29.6%'],['网络','IPv4 / IPv6','48 / 6','88.9% / 11.1%']
    ],
    acts:[ACT_COPY('协议分布'), ACT_OPEN('protocols', '协议分层')]
  },
  dedup: {
    tag:'重传', kpis:[['标记', '3'], ['重传', '1'], ['去重影响', '仅显示']],
    intro:'标记重复与重传包、给包加颜色/备注；去重只影响显示，导出仍保留原始包序。',
    cols:['包','类型','依据','动作'],
    rows:[['#1039','重传','同序号 + 同长度','标灰'],['#1044','重复 ACK','窗口未推进','折叠'],['#1050','乱序','序号跳跃','保留']],
    acts:['<button class="btn" data-act="toast" data-msg="已隐藏重传显示（原始包仍在会话中，导出不受影响）">隐藏重传</button>', ACT_OPEN('editpkt', '编辑封包')]
  },
  geo: {
    tag:'本地库', kpis:[['地址', '3'], ['公网', '2'], ['内网', '1']],
    intro:'地址归属与地理位置：GeoIP / ASN 库只读加载，离线可用；内网段单独标注，不外发查询。',
    cols:['地址','归属','国家/地区'],
    rows:[['142.250.72.14','Google LLC / AS15169','US'],['20.189.173.14','Microsoft / AS8075','HK'],['10.0.2.15','内网','—']],
    note:'库文件哈希与版本记录在配置中心；更新走离线包，不联网拉取。',
    acts:[ACT_OPEN('resolve', '名称解析'), ACT_OPEN('endpoints', '端点统计')]
  },
  nicca: {
    tag:'TLS', kpis:[['TLS 会话', '2'], ['已解密', '1'], ['密钥来源', 'SSLKEYLOGFILE']],
    intro:'证书与解密：展示本会话握手到的证书链与解密状态；解密只支持导入私钥 / SSLKEYLOGFILE，不做中间人劫持。',
    cols:['会话','TLS','证书 CN','解密'],
    rows:[['142.250.72.14:443','TLS 1.3','*.google.com','keylog 命中'],['20.189.173.14:443','TLS 1.2','*.bing.com','未解密']],
    acts:['<button class="btn" data-act="open-dialog" data-dialog="config">配置密钥</button>', ACT_OPEN('follow', '追踪流')]
  },
  pcap: {
    tag:'落盘', kpis:[['格式', 'pcapng · pcap · JSON'], ['当前文件', '4.2 MB'], ['单会话上限', '2048 MB']],
    intro:'存储与导出：会话可写 pcapng（含元数据）或 pcap（兼容），支持环形文件与磁盘上限；导出范围可限定过滤结果。',
    cols:['格式','目标','大小','状态'],
    rows:[['pcapng','netlens-2118.pcapng','4.2 MB','写入中'],['pcap','netlens-2118.pcap','3.8 MB','待导出'],['JSON','—','—','仅元数据 + 解析结果']],
    note:'环形文件达到上限后按会话滚动覆盖，先写 header 再落盘，断电不产生半包。',
    acts:[ACT_OPEN('pcapfile', '文件与命令行'), ACT_COPY('存储与导出')]
  },
  pcapfile: {
    tag:'离线', kpis:[['操作', '4'], ['输出', '合并 / 分割 / 过滤'], ['依赖', '用户自装 tshark']],
    intro:'文件与命令行：合并 / 分割 / 截断已有抓包文件，或把当前过滤条件导出为 tshark 命令；外部工具只调用用户自装版本，不随包分发。',
    cols:['操作','输入','输出','等价命令'],
    rows:[['合并','a.pcapng + b.pcapng','merged.pcapng','mergecap -w'],['分割','big.pcapng','part-%03d.pcap','editcap -c 10000'],['信息','a.pcapng','—','capinfos a.pcapng'],['过滤导出','当前会话','filtered.pcapng','tshark -r … -Y … -w …']],
    note:'所有命令在执行前展示完整命令行，用户确认后才运行（§22 外部工具边界）。',
    acts:[ACT_OPEN('pcap', '存储与导出'), ACT_OPEN('lua', '插件与脚本')]
  },
  lua: {
    tag:'脚本', kpis:[['插件', '3'], ['启用', '2'], ['最慢', '1.2 ms']],
    intro:'插件与脚本：Lua 解析器 / 自定义列 / 统计插件；脚本在独立 Worker 中运行，超时与异常只影响该插件。',
    cols:['插件','类型','状态','耗时'],
    rows:[['http2-parser','Lua 解析','启用','0.4 ms'],['tcp-reassemble','C 插件','启用','1.2 ms'],['my-column.lua','自定义列','停用','—']],
    note:'插件只读包、不可发网络请求；写回必须走「改写草案」通道（§14）。',
    acts:[ACT_OPEN('decoder', '解码器'), ACT_COPY('插件与脚本')]
  },

  /* ===================== 应用通道（FatbeansCreater） ===================== */
  applist: {
    tag:'按 PID 归属', kpis:[['应用', '4'], ['已归属', '3'], ['命中', 'Exact 2 · High 1']],
    intro:'应用与进程：运行实例 / 应用身份 / 子进程三层视图，显示每个应用的包数、归属强度与 PID 命中率；选择后即成为本通道抓包范围。',
    cols:['应用','进程','包','归属'],
    rows:[['Chrome','chrome.exe ×6','6','Exact 100%'],['微信','WeChat.exe ×2','2','Exact 100%'],['钉钉','DingTalk.exe ×3','1','High 82%'],['终端','WindowsTerminal.exe','0','—']],
    acts:[ACT_PICKER, '<button class="btn" data-act="page" data-value="diag">归属诊断</button>'],
    note:'归属基于 WinDivert FLOW/SOCKET 事件的 PID（NETWORK 层本身不带 PID），未知包有界等待后异步回填。'
  },
  listfilter: {
    tag:'Fatbeans ListFilter', kpis:[['条件', '5'], ['包含', '3'], ['排除', '2']],
    intro:'列表过滤：按进程 ID / 进程名 / 源IP / 目标IP / 源端口 / 目标端口 / URL / 请求头 / 请求体 / 响应头 / 响应体筛选，且每项都可「排除」。',
    cols:['字段','条件','值','类型'],
    rows:[['进程名','等于','WeChat.exe','包含'],['目标 IP','等于','127.0.0.1','包含'],['URL','正则','/cgi-bin/','包含'],['进程 ID','等于','4 / 892','排除'],['响应体','包含','"code":0','排除']],
    note:'包含与排除同时生效时先包含后排除；条件组支持 AND/OR（与拦截规则共用 FilterGroup 结构）。',
    acts:[ACT_OPEN('applist', '应用与进程'), ACT_OPEN('intercept', '拦截器')]
  },
  appstats: {
    tag:'应用维度', kpis:[['应用', '4'], ['总字节', '8.1 KB'], ['占比最高', 'Chrome 38.4%']],
    intro:'应用流量视角的统计：哪个应用占了多少带宽、主要在跟谁通信，用于定位「谁在偷跑流量」。',
    cols:['应用','包','字节','占比'],
    rows:[['Chrome','6','4.6 KB','38.4%'],['微信','2','2.1 KB','17.5%'],['钉钉','1','1.4 KB','11.7%'],['终端','0','0 B','0%']],
    acts:[ACT_OPEN('apptime', '看时序'), ACT_OPEN('listfilter', '列表过滤')]
  },
  apptime: {
    tag:'耗时', kpis:[['请求', '2'], ['最慢首字节', '42 ms'], ['最慢下载', '8 ms']],
    intro:'时序与耗时：按请求 → 响应居中展示，标出 DNS / 连接 / 首字节 / 下载四段耗时，快速找慢在谁身上。',
    cols:['请求','DNS','连接','首字节','下载'],
    rows:[['POST /cgi-bin/mmwebwx-bin/webwxsendmsg','1 ms','3 ms','42 ms','8 ms'],['GET /api/dingtalk/status','0 ms','2 ms','18 ms','4 ms']],
    note:'跨时钟源按 CaptureSequence 排序，不用墙上时间排序（§21 顺序保证）。',
    acts:[ACT_OPEN('appstats', '应用流量'), ACT_COPY('时序与耗时')]
  },
  scheme: {
    tag:'SenderScheme', kpis:[['方案', '3'], ['选中包', '0'], ['导出', 'JSON 可复用']],
    intro:'发送方案：把选中的包组织成方案（循环模式 / 次数 / 间隔区间 / 是否包含响应等待），可导出给团队复用。',
    cols:['方案','循环','次数','间隔','选中包'],
    rows:[['默认方案','单次','1','—','0'],['登录压测','循环','50','150–150 ms','4'],['登录压测（含等待响应）','循环','50','150–150 ms + 等响应','4']],
    acts:[ACT_OPEN('appsend', '去发送', true), ACT_OPEN('http', 'HTTP 发送器')]
  },
  proxy2: {
    tag:'ProxyLevel2', kpis:[['SOCKS5', PROXY_CFG.socks5], ['HTTP', PROXY_CFG.http], ['上游', PROXY_CFG.upstream ? PROXY_CFG.upstreamAddr : '直连']],
    intro:'二级代理：本机代理再经上游（SOCKS5 / HTTP）转发，用于抓「必须走公司代理」的应用；绕过列表与作用域单独配置。',
    cols:['项目','值'],
    rows:[['SOCKS5 监听', PROXY_CFG.socks5],['HTTP 监听', PROXY_CFG.http],['上游', PROXY_CFG.upstream ? PROXY_CFG.upstreamAddr : '直连'],['绕过', PROXY_CFG.bypass]],
    acts:['<button class="btn" data-act="open-dialog" data-dialog="proxy">代理设置</button>', ACT_OPEN('webhook', 'WebHook')]
  },
  codec: {
    tag:'9 个内置', kpis:[['插件', '9'], ['启用', '3'], ['命中', '23']],
    intro:'编解码插件：请求/响应体按插件链解码（AES / DES / RC4 / XXTEA / XOR / Protobuf / BSON / AMF / FlatBuffers），链式可叠加，解码只作用于显示副本。',
    cols:['插件','方向','状态','命中'],
    rows:[['AES','响应体','启用','12'],['DES','请求体','停用','0'],['RC4','响应体','停用','0'],['XOR','请求体','启用','3'],['Protobuf','双向','启用','8'],['BSON / AMF / FlatBuffers','双向','停用','0']],
    note:'插件参数（key / iv / 模式）存在插件配置里，导出分享时可选择是否携带密钥。',
    acts:[ACT_COPY('编解码插件'), ACT_OPEN('values', '取值器')]
  },
  publish: {
    tag:'创客', kpis:[['规则包', '拦截 2 · 修改 1 · 回复 0'], ['加密', '开'], ['授权', '卡密']],
    intro:'打包与授权：把本次的拦截 / 改写 / 回复规则导出为独立应用（加密打包），可选卡密、机器码、时限授权；核心逻辑不下发。',
    cols:['项目','说明','状态'],
    rows:[['规则包','拦截 2 · 改写 0 · 回复 1','已选'],['加密','配置加密 + 规则签名','开'],['授权模式','卡密 / 机器码 / 时限','卡密'],['中控','授权下发与回收','未连接']],
    note:'打包产物只含规则与运行时，不含抓包驱动；授权校验失败时按「只读演示」降级，不直接退出。',
    acts:[ACT_COPY('打包与授权'), ACT_EXPORT('publish-package')]
  },

  /* ===================== Web 通道（Reqable + Fatbeans） ===================== */
  websess: {
    tag:'按域名', kpis:[['分组', '4'], ['请求', '7'], ['失败', '0']],
    intro:'会话分类：按域名 / 路径 / 状态码 / 协议（HTTP/1.1、HTTP/2、WS、SSE、gRPC）分组，先看「哪个接口在拖慢页面」。',
    cols:['分组','协议','请求','失败','平均耗时'],
    rows:[['www.google.com','HTTP/2','3','0','86 ms'],['cn.bing.com','HTTP/2','2','0','124 ms'],['ws://127.0.0.1:8888/ws','WS','1','0','—'],['127.0.0.1:8888/events','SSE','1','0','—']],
    note:'分类是视图，不是过滤器：切换分组不改变抓包，也不清空会话。',
    acts:[ACT_OPEN('waterfall', '时间线与瀑布'), ACT_OPEN('webfilter', '过滤器')]
  },
  webfilter: {
    tag:'URL 优先', kpis:[['条件', '5'], ['正则', '1'], ['排除', '1']],
    intro:'过滤器：URL / 方法 / 状态码 / 响应时间 / MIME / 来源应用组合筛选，支持正则与「排除」，规则可保存为常用视图。',
    cols:['字段','条件','值'],
    rows:[['URL','正则','/api/'],['状态码','≥','400'],['响应时间','>','500 ms'],['MIME','包含','application/json'],['域名','排除','*.doubleclick.net']],
    note:'过滤只影响列表与导出范围；断点与改写规则命中不受过滤影响（避免「看不见却仍被改」）。',
    acts:[ACT_OPEN('websess', '会话分类'), ACT_OPEN('webrdr', '重定向')]
  },
  webws: {
    tag:'WS / SSE', kpis:[['连接', '2'], ['帧/事件', '23'], ['状态', 'open ×2']],
    intro:'WS 与 SSE 流：按连接展示帧/事件数、方向与心跳，可展开看单帧内容；SSE 事件按 id / event / data 拆分。',
    cols:['连接','协议','帧/事件','心跳','状态'],
    rows:[['127.0.0.1:8888/ws','WS','18','30 s','open'],['127.0.0.1:8888/events','SSE','5','—','open']],
    note:'WS 帧按 opcode 区分文本/二进制/ping/pong；二进制帧自动尝试 protobuf/msgpack 只读预览。',
    acts:[ACT_COPY('WS / SSE 流'), ACT_OPEN('webmock', 'Mock 回复')]
  },
  waterfall: {
    tag:'瀑布', kpis:[['请求', '2'], ['总耗时', '262 ms'], ['最慢段', '下载 126 ms']],
    intro:'时间线与瀑布：请求按开始时间排布，分段显示 DNS / 连接 / TLS / TTFB / 内容下载，一眼看出串行还是并行。',
    cols:['请求','开始','TTFB','完成','分段'],
    rows:[['GET /','0 ms','42 ms','210 ms','DNS 1 · TCP 3 · TLS 38 · TTFB 42 · 下载 126'],['GET /api/user','210 ms','238 ms','262 ms','复用连接 · TTFB 28 · 下载 24']],
    note:'复用连接时 DNS/TCP/TLS 段为 0；HTTP/2 多路复用按 stream 并行展示。',
    acts:[ACT_OPEN('webstats', '状态与耗时'), ACT_COPY('瀑布时间线')]
  },
  webstats: {
    tag:'状态分布', kpis:[['请求', '6'], ['P95 耗时', '262 ms'], ['失败', '0']],
    intro:'状态与耗时统计：状态码分布、P95 耗时、失败原因（连接失败 / 超时 / 证书 / 5xx），用于回归对比。',
    cols:['指标','值','说明'],
    rows:[['2xx','5','正常'],['3xx','1','重定向'],['4xx / 5xx','0 / 0','无失败'],['P95 耗时','262 ms','含 TLS'],['连接失败','0','—']],
    acts:[ACT_OPEN('waterfall', '看瀑布'), ACT_OPEN('websess', '会话分类')]
  },
  collection: {
    tag:'集合', kpis:[['集合', '3'], ['环境', '2'], ['请求', '17']],
    intro:'集合与环境：把请求按集合（文件夹）组织，环境变量切换 baseUrl / token；发送与 Mock 共用同一份变量。',
    cols:['集合','请求数','当前环境','变量'],
    rows:[['登录排查','4','test','baseUrl, token'],['订单回归','12','staging','baseUrl, token, tenant'],['临时','1','—','—']],
    note:'环境变量里的 token 默认打码显示，导出集合时可选择剔除敏感值。',
    acts:[ACT_OPEN('webhttp', 'HTTP 发送/API 测试', true), ACT_OPEN('codegen', '代码生成')]
  },
  upstream: {
    tag:'上游', kpis:[['监听', WEB_CFG.listen], ['HTTPS 解密', WEB_CFG.httpsDecrypt ? '开' : '关'], ['作用域', WEB_CFG.scope]],
    intro:'上游与代理：监听地址、上游代理、绕过列表、系统代理接管与作用域（仅浏览器 / 全系统 / 指定应用）。',
    cols:['项目','值'],
    rows:[['监听', WEB_CFG.listen],['HTTPS 解密', WEB_CFG.httpsDecrypt ? '开' : '关'],['上游', PROXY_CFG.upstream ? PROXY_CFG.upstreamAddr : '直连'],['作用域', WEB_CFG.scope],['绕过', PROXY_CFG.bypass]],
    acts:['<button class="btn" data-act="open-dialog" data-dialog="proxy">代理设置</button>', '<button class="btn" data-act="open-dialog" data-dialog="upstream">二级代理列表…</button>']
  },
  webca: {
    tag:'证书', kpis:[['根证书', WEB_CFG.ca], ['HTTPS 解密', WEB_CFG.httpsDecrypt ? '开' : '关'], ['已解密域名', '2']],
    intro:'证书与 HTTPS：根证书状态、已安装目标、被解密域名清单；未信任时明确提示「只能看到 CONNECT 隧道」而不是空白。',
    cols:['项目','值','说明'],
    rows:[['根证书', WEB_CFG.ca, '需系统级信任后才可解密'],['HTTPS 解密', WEB_CFG.httpsDecrypt ? '开' : '关', '按域名可单独排除'],['已解密域名','2','google.com · bing.com'],['失败原因','—','证书未信任 / 客户端固定证书']],
    acts:['<button class="btn" data-act="web-toggle" data-value="https">切换 HTTPS 解密</button>', ACT_OPEN('upstream', '上游与代理')]
  },
  webexport: {
    tag:'HAR / curl', kpis:[['格式', '4'], ['默认脱敏', '开'], ['范围', '跟随过滤']],
    intro:'导入导出：导出 HAR（通用）、curl 命令、Postman/OpenAPI；导入 HAR 可回放分析，导出范围跟随当前过滤。',
    cols:['格式','用途','范围'],
    rows:[['HAR 1.2','通用抓包格式，可导入浏览器 DevTools','当前过滤'],['curl','单条请求命令行','选中请求'],['OpenAPI 3.0','由已抓接口生成草稿','按域名'],['Postman 集合','团队共享','按集合']],
    note:'导出默认剔除 Cookie / Authorization 明文，勾选「包含敏感信息」才写入。',
    acts:[ACT_OPEN('codegen', '代码生成'), ACT_OPEN('collection', '集合与环境')]
  }
};
