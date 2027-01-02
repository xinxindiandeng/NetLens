/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.21）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* 六平台元信息（字体/圆角/密度/抓包能力/诊断项）
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
/* =========================================================================
 * 2. 平台元数据（形态 / 密度 / 导航 / 窗口装饰 / 诊断组件 / 页面说明）
 * ========================================================================= */
const META = {
  windows: {
    name:'Windows', style:'Fluent', form:'桌面全功能（主战场）· Windows 10 22H2+ / 11（x64、Arm64）', desktop:true,
    font:'"Segoe UI Variable Text","Segoe UI","Microsoft YaHei UI","Microsoft YaHei",system-ui,sans-serif',
    fontLabel:'Segoe UI Variable', mono:'"Cascadia Mono","Consolas","Microsoft YaHei",monospace',
    radius:'8 dp（控件 4）', cardRadius:'8px', ctrlRadius:'4px', pillRadius:'6px', btnRadius:'4px', checkRadius:'4px',
    rowH:'30px', winRadius:'8px', dlgRadius:'8px', searchRadius:'4px', cardShadow:'none',
    density:'Compact（行高 28–32）', target:'32 dp（指针）', nav:'左侧 NavigationView + 顶部命令栏',
    win:'右上角最小化/最大化/关闭（Mica 可选）', motion:'150–250 ms · 缓出',
    capture:'WinDivert NETWORK 层', captureShort:'WinDivert', breakpoint:'Expanded（> 960 dp，超 960 用多列表格 + 右侧详情面板）',
    checkShape:'方',
    notes:{
      workspace:'侧栏 + 目标应用条 + 多列表格（7 列）+ 右侧详情面板 + 底部状态栏。行高 30 dp、指针目标 ≥ 32 dp，快捷键 Ctrl+K 搜索。',
      apps:'模态对话框（566 dp）：搜索 + 分组复选（方框）+ 实例说明 + 底部已选统计与主按钮；遮罩下仍可见工作台。',
      diag:'指标卡 6 项（3 列 × 2 行）+ 归属分布条 + 组件状态列表 + 迟到/未归属/缺口明细表。',
      wechat:'环境条（版本 / 角色 / 能力 / 授权 / 预设抓包 / 刷新 / 存储）+ 四页签（流量 / 小程序包 / 源码 / 关联）+ 解码侧栏；源码页签为文件树 + 只读代码查看 + 清单 / 风险，含对比视图与存储面板。'
    },
    diag:[
      ['WinDivert NETWORK 层','运行中','ok'],
      ['WinDivert FLOW/SOCKET 归属事件','运行中','ok'],
      ['OS 端点表（GetExtendedTcpTable）','已加载','ok'],
      ['ETW 网络归属（可选）','降级 · 未启用','warn'],
      ['FlowOwnerTable','128 项 · 命中 97%','ok'],
      ['TimestampMerger','水位 20ms · 队列 12 帧','ok']
    ]
  },
  linux: {
    name:'Linux', style:'Adwaita', form:'桌面全功能 · Ubuntu 22.04+ / Debian 12+ / Fedora 38+（无 WinDivert 路径）', desktop:true,
    font:'"Cantarell","Noto Sans CJK SC","Noto Sans SC","Microsoft YaHei",sans-serif',
    fontLabel:'Cantarell / Noto Sans', mono:'"Cascadia Mono","DejaVu Sans Mono","Consolas",monospace',
    radius:'10 dp（控件 6–8）', cardRadius:'10px', ctrlRadius:'6px', pillRadius:'8px', btnRadius:'8px', checkRadius:'4px',
    rowH:'34px', winRadius:'12px', dlgRadius:'12px', searchRadius:'8px', cardShadow:'none',
    density:'Standard（行高 32–36）', target:'32 dp（指针）', nav:'左侧 Sidebar + HeaderBar',
    win:'HeaderBar（客户端装饰 · 右侧圆形关闭）', motion:'200 ms · 标准曲线',
    capture:'AF_PACKET · CAP_NET_RAW', captureShort:'AF_PACKET', breakpoint:'Expanded（> 960 dp，多列表格 + 右侧详情面板）',
    checkShape:'方',
    notes:{
      workspace:'HeaderBar + 左侧 Sidebar + 目标应用条 + 多列表格 + 详情面板 + 状态栏。行高 34 dp，分隔线 1 px，焦点环明显（键盘可达）。',
      apps:'模态对话框：搜索 + 分组复选（方框）+ 底部统计与主按钮；HeaderBar 保持系统风格。',
      diag:'指标卡 6 项 + 归属分布条 + 归属组件列表（AF_PACKET / proc / eBPF 可选）+ 异常明细。',
      wechat:'HeaderBar + 环境条 + 四页签（流量 / 小程序包 / 源码 / 关联）+ 解码侧栏；包行与源码树用紧凑行高，焦点环明显，存储面板沿用对话框样式。'
    },
    diag:[
      ['AF_PACKET（CAP_NET_RAW）','运行中','ok'],
      ['/proc/net 归属（socket inode）','运行中','ok'],
      ['eBPF 归属源（可选）','未启用','warn'],
      ['FlowOwnerTable','96 项 · 命中 96%','ok'],
      ['TimestampMerger','水位 20ms · 队列 8 帧','ok']
    ]
  },
  macos: {
    name:'macOS', style:'macOS', form:'桌面全功能 · macOS 13+（Apple Silicon / Intel，直装版优先）', desktop:true,
    font:'-apple-system,"SF Pro Text","PingFang SC","Microsoft YaHei",sans-serif',
    fontLabel:'SF Pro / 苹方', mono:'"SF Mono","Cascadia Mono","Consolas",monospace',
    radius:'10 dp（控件 6）', cardRadius:'10px', ctrlRadius:'6px', pillRadius:'999px', btnRadius:'6px', checkRadius:'5px',
    rowH:'30px', winRadius:'10px', dlgRadius:'12px', searchRadius:'8px', cardShadow:'none',
    density:'Standard（行高 28–32）', target:'32 dp（指针）', nav:'左侧半透明 Sidebar + 统一工具栏',
    win:'左上角红黄绿交通灯', motion:'200–300 ms · 弹簧',
    capture:'BPF · libproc', captureShort:'BPF', breakpoint:'Expanded（> 960 dp，半透明侧栏 + 表格 + 详情面板）',
    checkShape:'方',
    notes:{
      workspace:'交通灯标题栏 + 半透明侧栏（backdrop blur）+ 目标应用条 + 多列表格 + 详情面板 + 状态栏；侧栏选中项圆角 6 dp。',
      apps:'模态面板（背景模糊，圆角 12 dp）：搜索 + 分组复选 + 底部统计与主按钮；按钮圆角 6 dp。',
      diag:'指标卡 6 项 + 归属分布条 + 归属组件（BPF / libproc / pktap 可选）+ 异常明细。',
      wechat:'交通灯标题栏 + 环境条 + 四页签 + 解码侧栏；圆角 6 dp 按钮与 chip；源码页签文件树用等宽字体，存储面板为独立模态面板。'
    },
    diag:[
      ['BPF 设备（已授权）','运行中','ok'],
      ['libproc 归属','运行中','ok'],
      ['pktap 元数据（可选）','未启用','warn'],
      ['沙箱限制检测','直装版 · 无限制','ok'],
      ['TimestampMerger','水位 20ms · 队列 6 帧','ok']
    ]
  },
  android: {
    name:'Android', style:'Material 3', form:'移动端（手机/平板）· Android 10+（API 29+）· VPN 模式精简抓包', desktop:false,
    font:'"Roboto","Noto Sans SC","Microsoft YaHei",sans-serif',
    fontLabel:'Roboto / 系统中文', mono:'"Roboto Mono","Cascadia Mono","Consolas",monospace',
    radius:'16 dp（卡片）/ 28 dp（胶囊）', cardRadius:'16px', ctrlRadius:'12px', pillRadius:'999px', btnRadius:'999px', checkRadius:'2px',
    rowH:'64px', winRadius:'38px', dlgRadius:'24px', searchRadius:'28px', cardShadow:'0 1px 2px rgba(0,0,0,0.07)',
    density:'Comfortable（行高 ≥ 48）', target:'48 dp', nav:'底部 NavigationBar + TopAppBar',
    win:'无窗口（全屏 + 安全区）', motion:'300 ms · 强调曲线',
    capture:'VpnService TUN', captureShort:'VpnService', breakpoint:'Compact（< 600 dp，单列 + 底部 3 项 NavigationBar）',
    checkShape:'方',
    notes:{
      workspace:'TopAppBar + 抓包状态卡（surface container，圆角 16 dp）+ 应用 Chips 横向滚动 + 包卡片（两行，触控 ≥ 64 dp）+ 右下 58 dp FAB。',
      apps:'全屏 Bottom Sheet（顶部 24 dp 圆角 + 拖拽条）：胶囊搜索框（28 dp 圆角）+ 分组复选列表 + 底部胶囊主按钮。',
      diag:'2 列指标卡 + 归属分布卡 + 组件状态卡 + 异常明细卡；触控目标 ≥ 48 dp。',
      wechat:'移动端只读子集：授权页 + 包列表卡片 + 只读源码 / 清单 + 关联分组；抓包 / 解包 / 导出 / 存储清理禁用并说明需桌面端或远程 CoreHost。'
    },
    diag:[
      ['VpnService TUN','已授权 · 前台服务','ok'],
      ['getConnectionOwnerUid（API 29+）','可用','ok'],
      ['UID → 包名归属','运行中','ok'],
      ['后台采集（前台服务 + 常驻通知）','运行中','ok'],
      ['原始帧抓包','不支持 · 仅 IP 层 TUN','off'],
      ['本地解析 / 会话库','精简子集','ok']
    ]
  },
  ios: {
    name:'iOS', style:'iOS', form:'移动端伴侣 · iOS 16+ · 远程 CoreHost 查看 + 本机代理/隧道（需 entitlement）', desktop:false,
    font:'-apple-system,"SF Pro Text","PingFang SC","Microsoft YaHei",sans-serif',
    fontLabel:'SF Pro / 苹方', mono:'"SF Mono","Cascadia Mono","Consolas",monospace',
    radius:'10–14 dp（分组卡片 12 dp）', cardRadius:'12px', ctrlRadius:'10px', pillRadius:'999px', btnRadius:'12px', checkRadius:'50%',
    rowH:'56px', winRadius:'46px', dlgRadius:'14px', searchRadius:'10px', cardShadow:'none',
    density:'Comfortable（行高 ≥ 44）', target:'44 pt', nav:'底部 TabView + 大标题',
    win:'无窗口（安全区 + 灵动岛 + Home 指示条）', motion:'300 ms · 弹簧 / 淡入',
    capture:'远程 CoreHost', captureShort:'CoreHost', breakpoint:'Compact（< 600 dp，大标题 + 分组列表 + 5 项 TabView）',
    checkShape:'圆',
    notes:{
      workspace:'大标题（30 pt）+ 分段控件（全部 / 已归属 / 未归属）+ 抓包状态卡 + 应用 Chips + 分组列表式包卡片（圆角 12 dp、内部分隔线）+ 底部 5 项 TabView。',
      apps:'全屏 Sheet（圆角 14 dp + 拖拽条）：圆角 10 dp 搜索框 + 分组圆角列表 + 圆形勾选（仅勾选态高亮，不铺行背景）+ 底部通栏按钮。',
      diag:'大标题「诊断」+ 2 列指标卡 + 分组卡片 + 组件状态 + 异常明细；小组件风格圆角 12 dp。',
      wechat:'大标题「微信与小程序」+ 胶囊页签（包列表 / 源码·清单 / 关联）+ 分组卡片；只读子集，抓包 / 解包 / 导出需桌面端或远程 CoreHost。'
    },
    diag:[
      ['远程 CoreHost 连接','wss 已配对 · 指纹固定','ok'],
      ['NEPacketTunnelProvider','未启用 · 受限','warn'],
      ['本机应用归属','不支持（Unknown）','off'],
      ['CoreEvent 续订（AfterSequence）','正常','ok'],
      ['本地解析引擎','仅精简子集','ok']
    ]
  },
  harmonyos: {
    name:'HarmonyOS（鸿蒙）', style:'HarmonyOS Design', form:'移动/平板/PC 伴侣客户端 · HarmonyOS NEXT（API 12+）· ArkTS/ArkUI', desktop:false,
    font:'"HarmonyOS Sans SC","HarmonyOS Sans","Noto Sans SC","Microsoft YaHei",sans-serif',
    fontLabel:'HarmonyOS Sans', mono:'"HarmonyOS Sans","Cascadia Mono","Consolas",monospace',
    radius:'16 dp（卡片）/ 胶囊按钮', cardRadius:'16px', ctrlRadius:'12px', pillRadius:'999px', btnRadius:'999px', checkRadius:'50%',
    rowH:'62px', winRadius:'38px', dlgRadius:'22px', searchRadius:'20px', cardShadow:'0 3px 12px rgba(20,40,90,0.06)',
    density:'Comfortable（行高 ≥ 48）', target:'48 vp', nav:'底部 Tabs + 顶部标题栏',
    win:'无窗口（全屏 + 安全区 + 挖孔）', motion:'250 ms · 曲线',
    capture:'远程 CoreHost', captureShort:'CoreHost', breakpoint:'Compact（< 600 dp，单列卡片 + 底部 4 项 Tabs）',
    checkShape:'圆',
    notes:{
      workspace:'顶部标题栏 + 抓包状态卡（圆角 16 dp + 胶囊按钮）+ 应用 Chips + 包卡片（圆角 16 dp、轻阴影）+ 右下胶囊 FAB；无本地解析引擎。',
      apps:'全屏半模态 Sheet（顶部 22 dp 圆角 + 拖拽条）：圆角 20 dp 搜索框 + 圆角 16 dp 分组卡片 + 圆形勾选 + 底部胶囊按钮。',
      diag:'2 列指标卡 + 分布卡 + 组件状态（含 RemoteCoreSession / VpnExtensionAbility 状态）+ 异常明细。',
      wechat:'顶部标题栏 + 胶囊页签（包列表 / 源码·清单 / 关联）+ 圆角 16 dp 卡片；只读子集，抓包 / 解包 / 导出需桌面端或远程 CoreHost。'
    },
    diag:[
      ['RemoteCoreSession（CoreHost）','已连接 · TLS WebSocket','ok'],
      ['VpnExtensionAbility（可选）','不可用 · 入口隐藏','off'],
      ['设备侧解析 / 归属引擎','不适用（全部在 CoreHost）','off'],
      ['CoreEvent 续订（AfterSequence）','正常','ok'],
      ['RemoteEnvironment','由 CoreHello 填充（只读）','ok']
    ]
  }
};
