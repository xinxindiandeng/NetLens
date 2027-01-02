# NetLens UI 设计与交互规范 v3.142（多平台 · 界面信息架构 · 工作台视图 · MVVM 与组件库 · 微信与小程序工作台）

> 本文档是 NetLens 的**界面与交互规格**，自《架构设计-v2-内核模块服务应用UI.md》拆出，**章节号沿用原文**（§23 / §24 / §26 / §27 / §28 / §29，§25 为结束标记；v3.10 新增 §30 / §31；v3.11 新增 §32；v3.12 §32 增补状态机与手动画像 / 对比 / 存储入口；v3.13 补齐 §32 原型同步；v3.14 §23.1 增补移动端接入形态 A–E；v3.15 版本对齐，无界面内容变更），所有历史交叉引用无需改写。
> 范围：六端平台形态与跨端 UI 设计系统、上下文菜单与包字节查看、工作台信息架构与面板注册、布局 / 会话 / 配置中心、双模式抓包与协议自适应工具箱、三通道隔离与三张工作台分类视图（网卡 easytshark / 应用 FatbeansCreater / Web Reqable）、**UI 实现架构（MVVM + 13 个界面服务）、TKCode.Arc 组件库接入，以及微信与小程序工作台（§32）**。
> 不在本文范围：内核契约、模块、服务、应用层、日志与异常、许可证、依赖选型 → 见《架构设计-v2-内核模块服务应用UI.md》**§0–§22、§30**。
> 实现载体：客户端实现依据＝**描述层** `docs/ui-spec/`（入口 `docs/ui-spec/README.md`：页面 / 面板 / 动作 / 字段契约 + 原型 vs 客户端反误判清单；生成物由 `node tools/ui-spec.js` 从原型抽取事实，`node tools/ui-spec.js --check` 校验）；UI 参考原型 `docs/ui-prototype/netlens-ui-platforms.html`（v3.26，**UI 演示层，非实现依据**；零构建，`node docs/ui-prototype/tests/channels.check.js` / `toolbox.check.js` / `wechat.check.js` / `contrast.check.js` / `buttons.check.js` / `seq.check.js` / `surface.check.js` / `content.check.js` 八个自检）。

> **版本索引**（UI 专项版本线；v3.16–v3.37 与架构主文档各自演进、同号可能不同义；v3.38–v3.70 跨层条目已回填主文档版本记录，细节以主文档为准）
> - **v2.8**：多平台支持与跨端 UI 规范（§23）。
> - **v2.9 / v2.9.1**：上下文菜单与包二进制 / 文本查看、行号标尺 / 查找 / 选区备注（§24）。
> - **v3.0**：参考 Fatbeans Creater 的工作台信息架构与 18 面板（§26）。
> - **v3.1**：工作台布局重排、会话管理与配置中心（§27）。
> - **v3.2**：双模式抓包与协议族自适应工具箱、UI 工程化拆分（§28）。
> - **v3.3–v3.8**：三通道隔离与会话绑定、一页一通道导航、六分组工具目录，以及三张工作台视图（v3.7 网卡 easytshark、v3.8 应用 / Web）（§29）。
> - **v3.9**：**仅同步版本号**——架构主文档 v3.9 做了审计修正与文档拆分（§10 / §11.7 迁出为《功能归属总表》《事件码总表》），本规范内容未变；文件名保留 `-v3.8` 以免断链。跨文档入口见「文档地图」。
> - **v3.10**：新增 **§30 UI 实现架构（MVVM 与界面服务）**：View / ViewModel / UI 服务 / 组合根四层与依赖方向、ViewModel 规范（源生成、批量刷新、生命周期、headless 可测）、**13 个 UI 服务契约表**（导航 / 弹窗 / 通知 / 忙碌 / 主题 / 面板 / 剪贴板 / 文件选择 / 快捷键 / 本地化 / 浮层 / 错误呈现 / 调度）、装配与生命周期、视图规则、ArchTest 五项、失败码与验收；新增 **§31 TKCode.Arc 组件库接入规范**：选型依据（MIT、Avalonia `[12.2.1,13)`、AOT 友好）、包清单（必引 / 按需 / 禁引）、`UseArc` 初始化与主题映射、需求 → 控件映射、边界与封装、升级兼容、体积预算、降级与验收。
> - **v3.11**：新增 **§32 微信与小程序工作台**：入口与导航（一个页面四页签，不是第四条通道）、环境条 + 流量/小程序包/源码/关联四页签 + 解码侧栏、首次授权/解包/解码/关联流程交互、状态与错误文案、徽标语义与代码查看器美化规范、键盘与可访问性、`WX-*` 失败降级、12 项验收。架构集成见主文档 §30，格式与合规见《[微信与小程序抓包解包解码.md](./微信与小程序抓包解包解码.md)》。
> - **v3.12**：**§32 微信与小程序工作台增补**：新增 §32.9 状态机与关键流程（顶层状态机 + 允许/禁止动作表）；手动画像覆盖（解包对话框「高级」）、跨版本包对比（源码页签「对比…」）、存储与清理（环境条「存储」→ 存储面板）三处入口与交互；新增 `WX-1004`（附 `override`）UI 表现与对应状态/错误文案；验收清单扩为 15 项（12–14 为 v3.12 新增，原型同步顺延为第 15 项 P3）。
> - **v3.13**：**§32 原型同步补齐（关闭审计 E3）**：`docs/ui-prototype/netlens-ui-platforms.html` 升 v3.9，新增独立页面 `?page=wechat`（左侧「专项」导航 + 四页签 + 合规门控 / 环境条 / 解码侧栏 / 包列表与解包进度 / 源码树与清单风险 / 对比视图 / 存储面板 / 手动画像对话框 / 移动端只读子集），不是第四条抓包通道；新增 `css/wechat.css`、`js/data/wechat.js`、`js/pages/wechat.js` 与 `tests/wechat.check.js`（69 条断言）；§32.8 第 15 项改为已完成。
> - **v3.14**：**§23.1 增补「移动端接入形态（A–E）」**（自归档旧方案迁入，与现行 M10 Tunnel / M11 DeviceBridge / `NetLens.WebConsole` 对齐）；文档地图版本对齐（主文档 v3.14、编程规范 v1.5、审计报告 v5.0、微信专项 v1.2）。无界面契约变更。
> - **v3.15**：**版本对齐（无界面内容变更）**——文档地图同步主文档 v3.15、功能表 / 事件码表 v3.15、微信专项 v1.3、编程规范 v1.6、审计报告 v5.1；`doc-lint` 增跨文档重复章节号、服务 / 用例唯一性、事件码已用码数 3 项检查（审计 v5.1 §8）。
> - **v3.16**：**§30 / §31 与代码对齐**：§30 改为手写 MVVM（`ObservableObject`/`AsyncCommand`，去掉 `CommunityToolkit.Mvvm`）、C# 控件树视图（去掉 `.axaml`/`UiKit`）、13 个服务契约按落地签名重写并补「已接线」验收、ArchTest 标为已实现 1 条 + 待补 4 条；§31 按 `TKCode.Arc` 1.1.0 单包重写（要求 Avalonia `≥12.1.5`，无 Dock/DataGrid/PropertyGrid/Ribbon/Markdown/QrCode、无 `Card`/`Toast`，`SegmentedItem` 为 internal），包清单 / 体积预算 / 控件映射 / 验收同步；§31.10 补界面服务落地行。
> - **v3.17**：**界面服务接线补齐**（契约不变，只接已有功能）：`IFilePickerService`（会话管理「浏览」选择导入 / 导出路径）、`IShortcutService`（`Ctrl+O` 会话管理 / `Ctrl+E` 导出 / `F5` 当前页刷新 / `Ctrl+Shift+F` 追踪流；启动时冲突告警 `UI-2001`）、`IDialogService`（仅在抓包进行中清空包表时确认——此时表格行不可恢复）、`INotificationService` + `IUiErrorPresenter`（状态栏右侧通知位 6 秒回落，未处理异常带 `UI-3001`）、`IShellBusyService`（导入 / 导出进忙碌区间）、`IThemeService`（配置中心外观三档；颜色令牌是构建期快照，应用后需重建窗口）、`ILocalizationService`（壳级标题与确认 / 取消文案）；§30.6 ArchTest 补 3 条（契约不出现 Avalonia 类型、界面服务实现不引用 `NetLens.Modules.*`、`ShellPage` 全部登记页面根控件）；`IPanelService` / `IOverlayService` 仍为已注册未接线。
> - **v3.18**：**工作台面板框架（最小可用）**：§26.3 增「落地现状」表——应用 / Web 工作台各 5 个面板（请求列表 · 会话 · 统计分析 · 改写 · 详情坞）在构造期经 `IPanelService` 显式注册，`ApplyPanelLayout` 订阅 `Changed` 编排页签显隐与详情坞列宽（274→0），隐藏当前视图时自动切到第一个可见视图、全部隐藏时兜底回「请求列表」；配置中心增「工作台面板」分区（按 Region 分组芯片开关），关掉某 Region 最后一个面板时拒绝并提示 `UI-2001`；`IPanelService` 由此接线（13 个契约中 12 个已接线，仅剩 `IOverlayService`）。Kernel `IWorkspacePanelRegistry` / 布局持久化 / 18 面板内容 / 能力门控仍未做，已在 §26.3 列明。
> - **v3.19**：**包行右键菜单（桌面最小闭环）**：`Ui.TableList` 增可选 `contextMenu` 工厂，右键命中的行自动选中并在打开时生成菜单，定位 / 点外关闭 / 键盘导航交给平台原生 `ContextMenu`；会话管理包行提供 复制包号 · 复制五元组 · 查看详情 · 在追踪流中查看（§24 增「落地现状」说明未做项：Kernel `Menus` 契约、插件贡献、`⋯` 溢出入口、长按档案、字节查看器）；复制失败不再静默，走通知位 `UI-2001`；`MainWindow.OpenFollow(long)` 抽出供工具栏 / 右键 / 快捷键共用。
> - **v3.20**：**字节查看器行格式（桌面最小闭环）**：§24.2 增「落地现状」——`HexDumpFormatter` 改为复用 Kernel `HexFormat`（`ToHex` / `ToText` / `FormatOffset`），补行号列、两行表头与 `00…0F` 字节序号标尺（中文列名按显示宽度补齐对齐）；行宽固定后文本选区经 `TryMapSelection` 纯算术映射回字节区间，详情坞底部新增选区信息条（偏移区间 · 长度 · 十六进制 · 文本），「复制」改为有选区时复制选中字节的十六进制；多来源 / 分区色带 / 每行字节切换 / 查找 / 选区备注 / `.bin` 导出仍待做（依赖 Kernel `IPacketByteSource` 与 `PacketBinaryViewService`，已在 §24.2 列明）。
> - **v3.21**：**字节查看器每行字节与查找**：§24.2「落地现状」续记——每行字节 8 / 16 / 32 三档芯片（行号、偏移与字节序号标尺同步重排，旧选区清空）；新增查找条（自动解析 Hex 或 UTF-8 文本查询、不重叠匹配、上限 500、`n/m` 计数与截断 `+`、`↑` / `↓` 循环回绕并选中命中字节滚到对应行）；命中字节 ↔ Hex 列字符区间由 `TrySelectRange` 换算，与 `TryMapSelection` 互逆；`Ctrl+F` / `F3` 快捷键、多来源、协议分区色带、编码与大小写切换、选区备注、`.bin` 导出仍待做。
> - **v3.22**：**字节查看器编码与大小写**：§24.2「落地现状」续记——工具栏加 `Auto / ASCII / UTF-8 / Latin-1` 编码芯片与 `Aa` 大小写芯片，切换即按当前档位（每行字节 / 编码 / 大小写）重建转储并重算命中；编码经 Kernel `HexFormat.ToText` 按整窗判定回退（Auto 严格 UTF-8 失败回退 Latin-1，表头显示「回退」），文本列名由 `HexFormat.ColumnHeaders` 生成；大小写经 `HexFormat.ToHex` 同时作用于行内 Hex、选区信息条与复制结果，字节序号标尺恒为大写。`Ctrl+F` / `F3`、多来源、分区色带、选区备注、`.bin` 导出仍待做。
> - **v3.23**：**字节查看器偏移基数**：§24.2「落地现状」续记——8 / 16 / 32 之后加 `0x` / `dec` 基数芯片，复用 Kernel `HexFormat.FormatOffset(offset, offsetBase)`：十六进制 8 位补零、十进制右对齐 8 位，列宽不变（表头、字节序号标尺与选区 / 命中映射无需重算）；选区信息条的偏移区间随基数显示。多来源、协议分区色带、选区备注、`.bin` 导出仍待做。
> - **v3.24**：**字节查看器查找手势**：§24.2「落地现状」续记——查找条改为按需显示（`Ctrl+F` 打开并切到字节视图、`F3` 下一处、`Esc` 关闭并清空选区）；`UiShortcutBinding` 同手势同命令去重、`MainWindow` 手势表改为 `Func<bool>` 处理器，由详情坞 `Root.IsEffectivelyVisible` 判定接管，未命中时让位给后续处理器；新增 1 条 UI 测试守住去重（重复登记不报冲突、注册表只留一条）。多来源、协议分区色带、选区备注、`.bin` 导出仍待做。
> - **v3.25**：**字节查看器多字节来源**：§24.2「落地现状」续记——字节视图新增**来源芯片**（原始帧 / 载荷 / 重组流 / 明文 / 改包预览），切换时清空选区、重读当前包该来源并把滚动复位（§24.2（2）各自的 0 偏移）。Kernel 新增 `ByteViewSource` 枚举，`PacketHexDto` 增 `Source` / `Unavailable` / `SourceNote`，`GetPacketHexUseCase` 增来源参数：`RawFrame` 取整帧，`TransportPayload` 取「传输层头之后」区间（长度按 `tcp.len` / `udp.length` 并夹到捕获长度内，来源说明显示载荷起点帧内偏移）；`ReassembledStream` / `DecryptedAppLayer` / `ModifiedPreview` 与 IP 分片、空载荷按 B4 返回 `Unavailable` + 原因，不显示伪数据。三个详情坞宿主页与两个视图模型的 `LoadPacketHexAsync` 同步增来源参数（缺省原始帧，工具箱调用不变）。新增 2 条服务测试守住载荷区间与不可用原因。协议分区色带、选区备注、`.bin` 导出、按窗口分页虚拟化仍待做。
> - **v3.26**：**字节查看器 `.bin` 导出**：§24.2「落地现状」续记——字节视图动作区新增「导出 .bin」：有选区只导出选中字节（与选区信息条同源的 `TryMapSelection` 映射）、无选区导出当前窗口全部字节，经 `IFilePickerService.PickSaveAsync` 选路径后 `File.WriteAllBytesAsync` 落盘，成功后头部信息回显「已导出 N B · 文件名」；按钮仅在字节视图显示，来源不可用（B4）时无字节可导出。协议分区色带、选区备注、按窗口分页虚拟化仍待做。
> - **v3.27**：**字节查看器协议分区色带**：§24.2「落地现状」续记——编码芯片行新增「色带」开关（默认开），`GetPacketHexUseCase` 按已解析层**起始偏移**切 `ByteRegion`（链路 / 网络 / 传输头各自到下一层开头、传输头之后到帧尾为应用层），换算到当前来源的 0 偏移并裁剪到窗口内，随 `PacketHexDto.Regions` 下发；`HexDumpFormatter.Band` 把分区映射成 Hex 列的字符区间（不跨行合并、同分区字节间的空格并入），详情坞用 `SelectableTextBlock.Inlines` 的 `Run.Background` 上 tint。底部图例列出色块 + 区间，点击即选中该分区字节并滚到其所在行。未做：逐字节悬停提示、填充区、文本列同步着色。
> - **v3.28**：**字节查看器实机校验与三处修正**（无新增功能）——启动即 `NullReferenceException`：`v3.25` 插入来源芯片时残留一处过早在 `_caseLabel` / `_bandLabel` / 偏移芯片创建之前调用的 `StyleRowChips()`，删除并把色带高亮并入构造末尾那次调用（README：UI 测试只覆盖纯函数，构造期顺序需实机跑）。图例由 `StackPanel` 改 `WrapPanel`（详情坞宽度放不下四段时「应用」不再被横裁，换行显示）。字节头部列宽 `Auto,Auto,*,Auto` 改 `Auto,Auto,Auto,*`（来源说明较长时按剩余宽度省略，不再挤走 8/16/32 与基数芯片）。实机取像素验证四段 tint 均已渲染：链路 `#E1E4E7`、网络 `#DAE6F9`、传输 `#F8E9CE`、应用 `#D4EFE6`；点图例「应用」后选区信息条显示 `偏移 0x0036–0x007e · 73 B`；切「载荷」来源后单段 `应用 0x0–0x48`，与 `TransportPayload` 起点一致。
> - **v3.29**：**字节查看器选区备注（§24.2（11））**：Kernel 新增 `NoteAnchor(PacketId, Source, ByteRange)` / `PacketNote` 与 `INoteStore` 契约，Storage 以 `SqlitePacketNoteStore` 落到会话库新表 `packet_notes`（`user_version` 1→2，随包级联删除，索引 `packet_id + source + byte_offset`），Application 新增 `ManagePacketNotesUseCase`（Add / List，校验空文本与 ≤200 字符，写入失败落 `STO-2005`，成功记 `BIN-1004` 只带 `packetId/source/offset/length` 不记文本）。详情坞「字节」页签底部新增 `＋ 选区备注` 与 chips 行：有选区（拖选或查找定位）才开编辑条，显示 `选区 0x起始–0x结束（N B）`，`Enter` 保存、`Esc` 取消，保存失败保留草稿并回显原因；chip 显示 `0x起始–0x结束 · 文本摘要`，点击即选中该 `ByteRange` 并滚到所在行；备注按 `pktId + source` 拉取，换来源不串。`Esc` 改为逐层关闭（备注编辑条 → 查找条）。新增 1 条服务测试守住「换来源不串 + 重开连接仍在」。实机验证：导入 `samples/demo.pcap` → 字节页签 → `Ctrl+F` 定位 `47 45 54` → 添加备注 → chip 出现、点击选中 `0x0036–0x0038`、切「载荷」后 chip 消失、重启应用后 chip 仍在。未做：行内 `.noted` 下划线标记、备注删除、`IAppEventBus.NoteChanged` 增量刷新、选区右键入口。
> - **v3.30**：**字节查看器文本列同步着色**（补 `v3.27` 色带的最后一处视觉缺口）：`HexDumpFormatter.Band` 增 `textColumn` 开关——同一分区映射同时给出文本列字符区间（每字节 1 字符、行内起点 `TextStart`，紧邻无分隔符），行尾 `PadRight` 留白不染色；详情坞 `ApplyHexText` 把 Hex 列与文本列两组片段按字符位置合并排序后用同一 `BandBrush` 上 tint，色带开关一次作用于两列。字符索引不受 Inlines 分片影响（选区 / 查找 / 备注映射仍走同一份转储文本）。新增 1 条 UI 测试守住文本列区间与行尾留白。实机：导入 `samples/demo.pcap` → 字节页签 → 四段色带与图例正常、`Ctrl+F` 定位 `47 45 54` 后选区信息条仍为 `偏移 0x0036–0x0038 · 3 B · 47 45 54`（分片后映射未偏移）。未做：`Padding` 填充区。
> - **v3.31**：**字节查看器逐字节悬停提示**：`HexDumpFormatter.TryByteAt` 把字符索引换算回字节偏移（Hex 列按槽位、文本列按 1 字符 1 字节，表头 / 标尺 / 行号与偏移列 / 行尾竖线与留白一律不命中），详情坞在 `SelectableTextBlock` 的 `PointerMoved` 上用 `TextLayout.HitTestPoint` 取字符位置，经 `ToolTip`（`ShowDelay` 250 ms）显示 `偏移 · 十六进制 · 协议分区 · 字符`（不可打印显示「不可打印」，偏移随 `0x` / `dec` 基数），指针离开或落到空白即清空。两列命中同一字节，提示与色带开关独立。新增 1 条 UI 测试守住两列映射与表头 / 留白不命中。实机：起 debug exe → 会话 #1 → 包 #1 → 字节页签渲染、色带图例与 `Ctrl+F` 选区映射均无回归；悬停气泡因当前 CU 无鼠标移动能力（仅 element_id 点击）未取到现场截图，内容生成走纯函数并由测试覆盖。
> - **v3.32**：**字节查看器填充区色带**（补齐 `v3.27` 色带的最后一段）：`GetPacketHexUseCase` 按网络层**声明的报文长度**切出 `ByteRegionKind.Padding`——IPv4 取 `ip.offset + ip.len`、IPv6 取 `ipv6.offset + 40 + ipv6.plen`；应用层区间由帧尾收到声明长度，尾部多出的字节（以太网最小帧补齐 / 不解析尾部）单独成段，无传输层（如 ICMP）时同样正确切分。声明字段缺失时返回 0、不产出填充区（宁可少一段色带，不臆造）。UI 侧零改动：`RegionLabel` / `BandBrush` / 图例的 `_` 默认分支已覆盖该枚举。新增 1 条服务测试（帧尾补 4 个 `0x00` → 填充区 `offset = 总长 - 4`、`length = 4`，且应用层止于其前一字节）。实机：会话 #2（66 B）→ 包 #1 → 字节页签，图例五段「链路 `0x0–0xD` / 网络 `0xE–0x21` / 传输 `0x22–0x35` / 应用 `0x36–0x3B` / 填充 `0x3C–0x41`」，填充区紫色带与「应用」不重叠。
> - **v3.33**：**详情坞可拖拽调宽**：`Ui.DockSplitter()` 统一分隔条外观（4 px、`ResizeDirection=Columns`），`CapturePage` / `LibraryPage` / 应用与 Web 工作台三处列定义改为 `*,Auto,274` 式并把坞放到末列（坞左边距 10→6，总间距不变）；`TxnWorkbenchPage.ApplyPanelLayout` 同步把分隔条的显隐与坞绑定，面板全部隐藏时列宽仍回 0。本机 CU 只有 `element_id` 点击、拖动落点打不中 4 px 分隔条（`drag` 工具虽存在但无 a11y 节点可锚定），故按「列定义 + 渲染无回归」记，拖动手感待真机鼠标复核。
> - **v3.34**：**字节查看器行内标记（`.noted`）**：`HexDumpFormatter` 把「字节 → 字符区间」抽成私有 `Collect`，`Band`（色带）与新增的 `Marks`（备注标记）共用同一套映射（不跨行合并、同段内空格并入），`Marks` 返回 `HexMark(Start, Length)`；详情坞渲染改为取色带片段与标记片段的**切断点并集**、单次双指针扫描定每段样式（`Run.Background` + `Run.TextDecorations = Underline`），无样式时仍退回纯文本，选区 / 查找的字符映射不变。备注增删后自动重绘。新增 1 条 UI 测试守住两列区间与跨行断开。
> - **v3.35**：**备注删除与增量刷新**：`INoteStore.RemoveAsync` + `SqlitePacketNoteStore` 的 `DELETE`（不存在返回 `false`），`ManagePacketNotesUseCase.RemoveAsync(PacketNote)` 校验 ID、区分 `storage.note.write_failed` / `app.note.not_found`，成功记 `BIN-1005`（只记 `noteId` 与包、来源）。Kernel 新增 `PacketNoteChanged(PacketId, Source)`，用例在添加 / 删除后经 `IEventBus` 发出；`CaptureViewModel` / `MainViewModel` 订阅并以 `NotesChanged` 事件转发，三个页面各自接到详情坞的 `RefreshNotes`（只有包与来源都命中才重读，无关变更不打扰）。备注 chip 右侧加 `×` 删除入口，失败在状态条回显。新增 1 条服务测试（删除清空列表 + 事件载荷 + 重复删除 NotFound）。
> - **v3.37**：**详情坞分隔条改自绘（真可拖拽）**：`Ui.DockSplitter()` 由 `GridSplitter`（视觉 4 px＝命中区 4 px）换成自绘 `DockSplitterBar`——竖线仍是 4 px，命中区扩到 10 px，横向双向箭头光标，按下即捕获指针，拖动按 `ResizeWidth(起始宽, 位移, 行宽)` 改**右侧坞列**的像素宽（夹在 `200`–总宽−`320`），星号列自动让位；聚焦后 `←/→` 各调 16 px（`AutomationProperties.Name = 详情坞宽度分隔条`）。三个页面继续共用同一工厂，`TxnWorkbenchPage._dockSplitter` 字段类型改为 `Control`。新增 1 条 UI 测试守住位移方向与两端夹取。实机（`SetProcessDPIAware` + `mouse_event` 模拟真实鼠标）：会话管理页分隔条由 client-x 1271 拖到约 1133，详情坞加宽约 120 px、包列表同步变窄；本机 CU 的 `drag` 对任何目标都不生效（连窗口标题栏都拖不动），故拖拽验证改走系统级鼠标模拟。
> - **v3.38**：**字节视图选区右键菜单**：详情坞的转储文本挂 `ContextMenu`——`复制选中字节（Hex）` / `导出选中字节 .bin` / `＋ 选区备注`，三项分别复用 `CopyAsync` / `ExportBytesAsync` / `OpenNoteEditor`，不新增动作逻辑；无选区时 `Opening` 取消，不弹空菜单。实机（系统级鼠标模拟）：在 `padding.pcap` 包 `#1` 的 Hex 列拖选出 `0x0000` 后右键，三项目录正常弹出、位置跟随光标；顺带确认拖选本身可用（此前 CU 无鼠标能力，一直没在实机上验过拖选）。
> - **v3.39**：**跨窗备注跳转**：备注锚点统一为「来源 0 起」的绝对偏移——保存时 `offset + _windowOffset`，chip 与编辑条的区间显示、底部偏移信息条一并换成绝对偏移；点 chip 时若锚点不在当前窗口（每窗 4096 B）内，先经 `DetailDock.WindowStartFor` 对齐翻到包含它的那一窗（复用 `LoadHexAsync` 重读，不另写读取逻辑），再换算成窗口内偏移选中，本窗内仍走原路径不重读。新增 1 条 UI 测试守住窗口对齐边界（`0` / `4095` / `4096` / `5000` / `8192`）。实机（系统级鼠标模拟）：`big.pcap`（5092 B）包 `#1` → 字节页签 → 点图例「应用」选中 `0x36–0xfff` → `＋ 选区备注` 存「跨窗备注」→ `窗 ▶` 翻到第 1 窗（`共 996 B`、`◀ 窗` 出现）→ 点该 chip，自动翻回第 0 窗并选中 `偏移 0x0036–0x0fff · 4042 B`，`◀ 窗` 随之隐藏。
> - **v3.40**：**详情坞宽度记忆（落盘 + 启动恢复）**：`Ui.cs` 新增 `DockLayout`（默认 274 px、上限 720 px），把坞宽落盘到会话库同目录的 `%LOCALAPPDATA%/NetLens/ui-layout.json`（一行 `dockWidth=356`）；文件缺失 / 读失败 / 越界 / 脏值一律回落默认宽度，写盘失败静默，均不阻断启动。`DockSplitterBar` 只在拖动结束（`PointerReleased`，且宽度真的变了）与 `←/→` 调宽后写盘，拖动过程中不落盘。三个工作台与会话管理页的坞列初始宽由硬编码 `274` 改为 `DockLayout.Width`，`TxnWorkbenchPage.ApplyPanelLayout` 面板显隐时也按记忆宽度恢复（此前每次显隐都会把列宽重置回 274）。新增 1 条 UI 测试守住「缺失回默认 / 写后读回取整 / 越界夹回上限 / 脏值回默认」。实机（系统级鼠标模拟）：会话管理页分隔条由 client-x 1271 拖到 1168（坞 274→356），`ui-layout.json` 同步为 `dockWidth=356`；关进程重启后分隔条落在 1169，宽度保持。
> - **v3.41**：**工作台面板显隐记忆（落盘 + 启动恢复）**：`DockLayout` 扩成 `UiLayout`（包内改名，默认坞宽 274 / 上限 720 不变），同一份 `ui-layout.json` 增加 `panel.<面板Id>=0|1` 键；`PanelService` 注册时按记忆覆盖注册方给的默认可见（关掉过的面板重启后仍关着），`SetVisible` 成功后写盘。为免单测写进真实用户目录，`PanelService` 的记忆读写改为构造期注入的 `Func<string,bool>` / `Action<string,bool>`，`AppComposition` 接 `UiLayout.IsPanelVisible` / `SetPanelVisible`，测试缺省只走内存。`UiLayout.ParseDockWidth` 顺带把读回的坞宽取整（px 无小数意义）。新增 1 条 UI 测试守住「坞宽读写 / 越界夹取 / 脏值回默认」与「注册按记忆恢复、切换写回」。实机（系统级鼠标模拟）：配置中心关掉应用工作台的「统计分析」→ `ui-layout.json` 出现 `panel.workbench.app.stats=0` → 重启后应用抓包页签只剩「请求列表 / 应用会话 / 拦截改写」，该面板的页签与内容保持收起。
> - **v3.42**：**协议工具箱补全（37 项中 30 项可执行）与文档对齐**：`ProtocolToolCatalog` 新增 20 项 `Implemented=true` 工具（VLAN、EtherType、MAC OUI、子网、ICMP、分片、RTT、DNS 记录类型/标志位、证书、SNI、密钥日志、QUIC 版本、JWT、Cookie、curl、HTTP/2 帧、WS 帧/掩码、JSON-RPC），工具箱页按清单动态展示 30 项「可执行」/ 7 项「规划中」（灰显不可执行）；文档地图对齐架构主文档 v3.26。〔**历史口径提示**：本条的 30 / 7 是 v3.42 当时状态；后续版本已把剩余 7 项补齐，`ProtocolToolCatalog` 当前 37 项全部 `Implemented=true`，阅读时以 **37/37 全部可执行、规划 0** 为准。〕
> - **v3.43**：**工作台面板内核化 · 字节查看器真虚拟化 · 独立应用事件总线 · 面板工作台内容**（代码：`NetLens.Kernel` / `NetLens.UI`）。① **Kernel 面板契约与布局持久化**：新增 `NetLens.Kernel.Workspaces`（`WorkspacePanelGroup` / `WorkspacePanelPlacement` / `WorkspacePanelAvailability` / `WorkspacePanelDescriptor`（含 `NeedsSelection`）/ `WorkspaceLayoutState` / `WorkspaceLayoutDefaults` / `WorkspaceCapabilitySnapshot` / `IWorkspacePanelRegistry` + `WorkspacePanelRegistry`（`All` 按分组 → 顺序 → Id 排序，`Resolve` 顺序 选中 → 模块 → 能力）/ `IWorkspacePanelStateStore` + `JsonWorkspacePanelStateStore`（`config/workspace.json`，去抖 500ms、原子写、坏文件备份 `.bad` 并记 `WKS-2001`）/ `InMemoryWorkspacePanelStateStore` / `WorkspaceLayoutService`（`DockWidth` / `ActivePanelId` / `FilterPresetId` / `Track` / 显隐 / 分组折叠 / `FlushAsync` / `Changed`）），布局记忆从 UI 层上收到内核；`LogEvents` 登记 `WKS-1001`（面板切换 Debug）/ `WKS-2001`（布局回退 Warn）/ `WKS-2002`（面板不可用 Warn）。② **独立应用事件总线**：新增 `IAppEventBus` / `TypedAppEventBus` 与 `NetLens.Kernel.Events`（`NoteChanged` / `PacketsAppended` / `CaptureStateChanged`），备注增删经总线广播，`DetailDock.RefreshNotes` 订阅增量刷新。③ **字节查看器真虚拟化**：新增 `HexTextView`（`Control` + `ICustomHitTest` + `EffectiveViewportChanged`，只绘制视口内可见行）与纯函数 `HexViewLayout`（`VisibleLines` / `LineText` / `ByteAt` / `CharIndexAt` / `BuildRuns` 等，10 条单测），`DetailDock` 字节页签由整段 `SelectableTextBlock` + `Inlines` 改为该控件，保留色带 / 备注下划线 / 选区 / 拖选 / 双击选字节 / `Ctrl+C` / `Ctrl+A` / 悬停命中 / 右键菜单 / 滚到行 / 跨窗备注行为。④ **面板工作台（20 面板）**：新增 `ShellPage.Panels` 与 `PanelWorkbenchPage`（左栏 7 组折叠与显隐记忆，右栏 loading / empty / error 三态），`PanelWorkbenchViewModel`（`Panels` / `Resolve` / `SnapshotLogs` / `WKS-1001` / `WKS-2002`）、`WorkspacePanelCatalog`（20 个描述符经 `ToUiPanel` 注册进 `IPanelService`，配置中心「工作区面板」分区统一开关）、`PacketDiff`（行 LCS 差异 + 统一 diff 文本）、`TrafficStatsSummary`（方向 / 结论 / 协议 / 流聚合）、`ComparePanel`、`LogPanel`；`detail` / `packet`（复用 `DetailDock` + 封包选择器）、`home`、`stats`、`compare`、`log`、`toolbox` 落地真实内容，其余 13 个面板按能力 / 模块门控显示原因与下一步动作（`decoder` 已登记但能力键未接线，走「能力未启用」）。新增 `HexViewLayoutTests`（10）、`PacketDiffTests`（5）、`TrafficStatsSummaryTests`（3）、`PanelWorkbenchViewModelTests`（7），`NetLens.UI.Tests` 88 项；文档地图对齐架构主文档 v3.27。
> - **v3.44**：**解码器与取值器面板落地（20 面板中 9 个真实内容）**。① **解码器（§26.4.11）**：新增 `DecoderViewModel`（`ShellViewModel.Decoder`）+ `DecoderPanel`：清单取自工具箱解码链路（`ListDecodersUseCase` / `RunDecoderUseCase`），输入框 +「解码 >>」/「编码 <<」+「复制结果」/「清空」/「刷新」，非法字符给中文原因（如「第 N 个字符 'x' 不是 Base64 合法字符」）且输出保持不变；`WorkspacePanelCatalog.Features` 增 `decoder` 能力键。② **取值器（§26.4.8「从封包取值」）**：新增 `NetLens.Services.Values.PacketValueReader`（偏移 + 长度 + 类型：整数 1/2/4/8 字节、浮点 4/8 字节，均按网络序大端；字节数组 Hex（展示超 32 字节截断、复制取全文）；字符串 UTF-8），越界给「可用范围 0–N」、长度不支持给支持集合，统一抛中文 `FormatException`；新增 `ValuesPanel`：「值名称（留空按『类型@偏移+长度』自动命名）」+ 类型芯片（整数 / 浮点 / 字节数组 / 字符串）+ 偏移 + 长度 +「从当前包取值」/「全部重算」/「清空列表」，值清单右键「复制结果 / 删除」，失败在结果列红字 + 状态栏同名原因；当前封包取「面板内已选 → 实时抓包当前包 → 会话库当前包」；`Features` 增 `values` 能力键。③ **测试与实机**：`NetLens.Services.Tests` 新增 `PacketValueReaderTests`（7 条：大端整数 / IEEE754 / Hex 截断 / UTF-8 / 越界可用范围 / 长度不支持 / Hex 入口），总数 166；`NetLens.Architecture.Tests` 16、`NetLens.UI.Tests` 90 全绿；实机验证解码器往返与取值器（`02 00 00 00` → `33554432 (0x2000000)`），长度 999 时行内红字「整数只支持 1 / 2 / 4 / 8 字节（当前 999）。」。
> - **v3.45**：**修复「会话管理 · 刷新」抛 `NullReferenceException`（根因在共享表格行模板）**。现象：点会话列表旁「刷新」后状态栏显示「失败：刷新会话列表异常：Object reference not set to an instance of an object.」，且列表只剩部分会话、名称被截断。根因：`MainViewModel.RefreshAsync` 先 `SessionItems.Clear()` 再逐条 `Add`，`Clear()` 走 Avalonia 的容器 Reset 回收路径，`ContentPresenter` 会以 `null` 内容重建行模板（`RecycleElementOnItemRemoved` → `ClearItemContainer`），而 `Ui.TableList` 的 `FuncDataTemplate` 直接把 `null` 交给单元格取值器，`SessionDto.Id` 取值即 NRE（堆栈落 `LibraryPage.BuildSessionColumns`，且异常从 `Clear()` 同步冒回 `RefreshAsync` 的 catch）。修复：在共享帮助类 `Ui.BuildRow` 加 `null` 守卫（返回同高透明空行），一处覆盖全部 `Ui.TableList`（会话 / 包列表 / 搜索结果 / 工作台 20 面板 / 配置中心），任何列表 `Clear()` 都不再触发同类崩溃；规则写入 §30.5（行模板必须容忍 `null`）。验证：实机点「刷新」两次，会话列表 3 行正常、状态栏「共 3 个会话」，无失败文案；`NetLens.Services.Tests` 166 / `NetLens.Architecture.Tests` 16 / `NetLens.UI.Tests` 90 全绿（该守卫在 Avalonia 渲染路径内，未引入 Headless 依赖，故以实机复测为准）。
> - **v3.46**：**取值器「添加简单值 + 添加表达式」落地**（§26.4.8 剩余四行中的两行；代码：`NetLens.Services` / `NetLens.UI`）。① **值模型与求值器**：新增 `NetLens.Services.Values.ValueItem`（`PacketValueItem` / `LiteralValueItem` / `ExpressionValueItem`）与 `ValueSetEvaluator`——清单按名索引（重名后者生效，避免 O(n²) 查找），`Evaluate(name)` 带结果缓存；简单值按类型解析（整数给 `42 (0x2A)`、浮点 `R` 格式、字节数组归一化大写 Hex、文本原样），表达式结果恒为文本；`MaxSteps = 10_000` 由 `Charge()` 统一计数，越限抛中文原因；循环检测在求值栈上做，报完整路径「循环引用：a → b → a。」且只标错该值、其他值照常求值（逐步求值不互相污染缓存）。② **表达式语法**：新增 `ValueExpression` 递归下降解析器（`MaxDepth = 32`），白名单函数 `lower / upper / trim / len / hex / num / sub / replace / concat`，参数可为 `{引用}`（取被引用行的复制文本）、`"字面量"` / `'…'`、整数与嵌套调用；未知函数 / 参数个数 / 缺右括号 / 缺逗号 / 引用缺 `}` / 字符串缺引号 / 嵌套过深 / `num` 非法 Hex / `sub` 与 `replace` 参数越界一律中文原因。③ **界面**：`ValuesPanel` 增来源芯片（`从封包` / `简单值` / `表达式`），按来源切换偏移 / 长度 / 类型 / 内容框的可用性与占位提示、按钮文案（`从当前包取值` / `求值`）；名称留空自动命名（封包 `类型@偏移+长度`、简单值 / 表达式按 `简单值 N` / `表达式 N`）；同名提交为替换、否则新增；只有清单里存在封包来源值时才读当前包字节。④ **测试与实机**：新增 `ValueSetEvaluatorTests`（7 条：按类型解析字面量 / 非法内容中文原因 / 白名单函数与嵌套 / 引用封包与其他值 / 表达式错误中文 / 循环引用报路径且其他值仍可用 / 嵌套过深中止），`NetLens.Services.Tests` 173、`NetLens.Architecture.Tests` 16、`NetLens.UI.Tests` 90 全绿；实机 `简单值 1 = Hello` → 结果 `Hello`、`表达式 2 = upper({简单值 1})` → `HELLO`、`表达式 3 = {表达式 2}` → `HELLO`、`表达式 1 = {表达式 1}` → 结果列红字与状态栏同为「循环引用：表达式 1 → 表达式 1。」。「新增分类 / 删除分类」「导入 / 导出」两行仍待做（需要 `ValueLibrary` 存储与方案 JSON 版本校验）。
> - **v3.47**：**取值器收尾「值分类 + 方案导入 / 导出」**（§26.4.8 七行全部落地；代码：`NetLens.Services` / `NetLens.UI`）。① **方案文档**：新增 `NetLens.Services.Values.ValueSetDocument`（`SchemaVersion` / `Categories` / `ItemCategories` / `Items`，`CurrentSchemaVersion = 1`）——`ToJson()` 用 `JsonSerializerDefaults.Web`（camelCase、缩进 2 空格）写出；`FromJson()` 先用 `JsonDocument` 单独校验 `schemaVersion`，再反序列化值清单，版本不一致 / 不是有效 JSON / 根节点非对象 / 缺 `schemaVersion` / 缺 `items` / 值名为空一律中文 `FormatException`，不吞异常也不半途导入。值定义的多态靠 `ValueItem` 上的 `[JsonPolymorphic(TypeDiscriminatorPropertyName = "source")]` + `packet` / `literal` / `expression` 三个 `[JsonDerivedType]`，`PacketValueKind` 加 `JsonStringEnumConverter`，方案文件因此是可读、可手改的 JSON。② **界面**：`ValuesPanel` 增分类行——`未分类` + 自定义分类芯片（选中项即新值归属）、`新分类名` 输入、`新增分类` / `删除分类`（空名与重名给中文原因；`未分类` 不可删；删分类时其下值 `SetCategory("")` 移入未分类，不丢值）、`导入…` / `导出…`（走 `IFilePickerService`，读 / 写失败与解析失败都在状态栏给中文原因）；表格增「分类」列（未分类显示「未分类」），`清空列表` 同时清分类。分类只是界面态，不落盘——方案 JSON 是唯一持久化形态（少一个存储与一份校验）。③ **测试与实机**：新增 `ValueSetDocumentTests`（4 条：三类值 + 分类往返且导入后仍可求值 / 版本 99 中文原因 / 坏 JSON 与缺 `schemaVersion` / 缺 `items`），`NetLens.Services.Tests` 177、`NetLens.Architecture.Tests` 16、`NetLens.UI.Tests` 90 全绿；实机依次验证：新增分类「登录」后状态栏回显且新值分类列显示 `登录`、`导出…` 落盘 294 B 方案（`schemaVersion` / `categories` / `itemCategories` / `items` 齐全）、`导入…` 恢复值行与分类芯片并回显「已导入 1 个值 · netlens-values.json」、`删除分类` 后该值变 `未分类` 且结果保留。
> - **v3.48**：**规则面板可操作壳（拦截器 / 修改器 / 回复器 / 重定向）**：此前这 4 个面板在引擎未接线时只有一页「不可用 + 原因」，什么也做不了；本轮按「先把能操作的做出来、缺什么写在横幅里」拆开——新增 `RuleShellPanel` + `RuleShellSpec`（`NetLens.UI`），一个壳覆盖 4 个面板：顶部保留 `W6` 不可用横幅（门控原因 + `Pending` 缺什么 + 「重试」）、下方规则表可新增 / 编辑 / 勾选 / 启用停用 / 上下移 / 删除，全部只在内存里，状态栏每次明示「规则引擎未接线，暂不会生效」，不伪造已生效。① **表单**：规则名 + 面板自定义字段（拦截器 1 个「匹配条件」、修改器 3 个「目标字段 / 操作 / 值」、回复器 2 个「匹配条件 / 回发内容」、重定向 3 个「协议 / 原地址 / 重定向至」），`保存` 做必填校验并给中文原因；空表单保存则新增一条。② **表格**：`#` / `✓`（批量勾选标记）/ 名称 / 条件（字段值用「 · 」拼接，空字段略过）/ 启用 / 说明；单元格用 `Binding` 绑到 `RuleRow` 的派生属性，勾选与启停即时刷新。③ **批量动作**：`全选` / `全否` / `启用` / `停用` / `删除` / `上移` / `下移`；`RuleRow.CanEnable` 守住「名称与每个字段都非空才可启用」（§26.4.3 / §26.4.9 的空条件不可启用），被拒条数在状态栏回显。④ **未做**：队列区（放行 / 丢弃 / 改后放行）、命中计数、干跑预览、规则导入 / 导出、修改器的「添加 HTTP 规则」快捷入口——都等对应模块。⑤ **测试与实机**：新增 `RuleShellTests`（3 条：空规则不可启用 / 条件列只拼非空字段且保存后说明变「本地草稿 · 未接线」/ 4 个面板都有壳定义且 `home` 无），`NetLens.Services.Tests` 177、`NetLens.Architecture.Tests` 16、`NetLens.UI.Tests` 93 全绿；实机验证拦截器（添加规则 → 填 `拦截 443` / `tcp.port == 443` → 保存 → 全选 → 启用，状态栏「已启用 1 条规则（未接线，不影响流量）」→ 删除）与重定向（双添加入口 + 三字段 + 条件列名「重定向至」）；过程中修掉两处布局问题：壳根控件必须显式加入 `_contentHost`（`ShowOnly` 只切可见性），以及表单行末尾按钮被挤出面板——`保存` / `清空表单` 移到动作行行首。
> - **v3.49**：**代理与 HTTP/2 观测落到界面 · 会话模式筛选**（代码：`NetLens.UI` / `NetLens.Cli`）。① **抓包页**：工具栏增「代理端口」输入框（`CaptureViewModel.ProxyPortText`，默认 8888，启动前校验 1–65535），菜单栏增「代理：开/关」「系统代理：开/关」chips 与「安装根证书」入口（`ProxyEnabled`/`SystemProxyEnabled`/`InstallCertificateAsync`），抓包结束状态追加代理提示与明文落库摘要（会话/连接/解密/HTTP/2 连接/包/字节/HTTP 事务/HTTP/2 事务）；② **会话管理页**：增「全部 / 抓包 / 代理」模式 chips（`MainViewModel.SessionModeFilter`/`SessionModeCounts`）与会话表「模式」列（`LibraryPage`）；③ 文档地图对齐架构主文档 v3.28。
> - **v3.50**：**代理摘要补 WS 消息计数**：抓包结束状态栏的代理明文摘要括号内增「WS 消息 N」（`ProxyRecordingSummary.WebSocketMessages`，经 `IExchangeSink.SubmitWebSocketMessagesAsync` 计数；批提交由 `ExchangeBatchPump` 攒批，界面无其他变化）；文档地图对齐架构主文档 v3.30。
> - **v3.51**：**微信与小程序工作台落地（替换占位页）**：`WeChatPage` + `WeChatViewModel` 实现合规授权门控（未授权仅显示「使用前确认」，不渲染任何包/文件数据）、导入/解包/删除/刷新/撤回授权、包列表与状态徽标、产物文件列表与只读内容预览（严格 UTF-8 文本、二进制占位、截断提示）；`ShellViewModel` 状态栏与 `MainWindow` 导航接线（`ShellPage.WeChat` 不再关闭）；落地范围为「合规确认 → 包导入/解包 → 产物文件只读预览/删除」子集，§32 中四页签流量/源码、解码侧栏、手动画像/对比/存储入口仍为规划。
> - **v3.52**：**应用抓包工作台接线修正与归属摘要**：`CaptureViewModel` 应用模式选择器由裸 PID 改为 `pid:<PID>`（裸数字会被 `ApplicationCatalogService` 当作 `apps` 列表序号），抓包结束经 `GetAppCaptureSummaryUseCase` 拉取会话归属并在状态栏追加「应用归属：N 个应用（前 3 个应用包数 / 流数）· 未归属 M 包」，无归属数据时展示首条提示；`AppComposition` 注入新增可选依赖，保留原构造兼容。
> - **v3.53**：**抓包中切换目标热更新（桌面接线）**：`CaptureViewModel` 可选注入 `UpdateCaptureTargetsUseCase` 并新增 `UpdateTargetsToSelectedAppAsync()`（仅按应用抓包进行中且已选应用时可用：以 `pid:<PID>` 选择器热更新会话目标，状态栏显示「目标已更新：会话 N · K 个目标（应用名）· 已有包与序号不变」；空闲/未选应用/宿主未接入/服务错误均回写「失败：…」）；`MainWindow` 应用 chips 在抓包进行中点击其他应用即切换选中并触发热更新（不中断抓包、不改已有包序号）；`AppComposition` 注入新增可选依赖。
> - **v3.54**：**抓包目标条 `CaptureTargetsBarViewModel` 落地 · 桌面多目标热更新**：① 新增目标条视图模型（`NetLens.UI`）：订阅 `CaptureScopeChanged` / `CaptureStateChanged`，把当前范围按 AppId 聚合为 `AppChipVm`（固定实例合并 PID 与实例数，身份目标标注含未来实例）；`RemoveAppAsync` / `AddAppAsync` / `ToggleChildrenAsync` 经 `UpdateCaptureTargetsUseCase` 真实热更新并保留排除项、固定实例/身份语义与子进程开关；最后一个目标拒绝移除（不静默退化为全量）；`RefreshStatsAsync` 经 `GetAppCaptureSummaryUseCase` 刷新归属统计，未归属率 >10% 或汇总提示写 `Warning`。② `ShellViewModel.TargetsBar` 与 `AppComposition` 注入；`MainWindow` 应用目标条抓包中显示范围 chips（× 移除、`+ 应用` 追加固定实例、`含子进程：开/关` 开关）、归属统计与警告，500ms 轮询同步刷新统计，属性变化投递 UI 线程重建。③ 桌面应用条在未抓包时保留运行中应用选择；抓包中切换为多目标热更新（不中断抓包、不改已有包序号）。
> - **v3.55**：**应用选择器 `AppPickerViewModel` + `AppPickerDialog` 落地 · 目标条 `PickAppsCommand` 热更新**：① 新增选择器视图模型：经 `ListCapturableAppsUseCase` 列出运行中应用（按 AppId 聚合多开实例、含系统应用开关、搜索），勾选集合跨搜索/刷新保留；`SelectedTargets` 按 `IncludeFutureInstances` 生成身份目标或固定实例目标（`pid:<PID>`）；`TryConfirm` 校验空选择 / 无运行实例 / 排除列表与已选应用 AppId 冲突并生成 `AppCaptureSelection`（含 `ExcludeAppIds`/`ExcludeSelectors`/`IncludeChildren`）；候选 DTO 暂无窗口信息：`OnlyWithWindow`/`IncludeBackground=false` 只写 `FilterNote`、`SelectWindowCommand` 落地为“仅选该应用”。② 新增 `AppPickerDialog` 模态对话框（搜索 / 选项复选 / 排除列表输入 / 多选列表 / 状态与摘要 / 取消 / 确定），`AppComposition` 注册并注入 `ShellViewModel.Picker`。③ 目标条 `CaptureTargetsBarViewModel` 增 `PickAppsCommand` / `PickAppsAsync` / `ApplySelectionAsync` / `AttachPicker`：桌面应用条「选择应用…」打开对话框，确认后经 `UpdateCaptureTargetsUseCase` 整体原子替换目标 / 排除项 / 子进程开关（取消不改范围，不中断抓包、不改已有包与序号）。
> - **v3.56**：**启动前多选：应用选择器接入开始抓包**：① `CaptureViewModel` 增 `AppSelection` / `HasAppSelection` / `AppSelectionText` 与 `ApplyAppSelection(AppCaptureSelection?)`：应用选择器确认的完整范围（身份目标 / 固定实例 / 排除项 / 含子进程）作为待启动范围保存；`BuildStartRequest` 在应用模式优先下发该范围（`Apps` / `AppIds` / `ExcludeApps` / `ExcludeAppIds` / `IncludeChildren`），未确认时回退为 `SelectedApp` 的 `pid:<PID>` 固定实例；`SelectedApp` 单选变更清空待启动范围、`ApplyAppSelection` 清空单选；两者皆空才提示先选择应用。② 未抓包时目标条右侧增「选择应用…」chip，打开 `AppPickerDialog` 确认后切到应用页/应用模式并保存待启动范围；未抓包摘要显示「已选 N 个目标 · 含子进程 · 排除 M 项」。③ 后端 `StartCaptureRequestDto` 增 `AppIds` / `ExcludeAppIds`，`StartCaptureUseCase` 合并 `Apps`/`AppIds` 与排除项交 `AppCaptureService.BuildScope` 解析，无 `AppCaptureService` 的 `AppIds` 返回结构化 `Unsupported`（不静默退化为全量）。
> - **v3.57**：**桌面归属诊断页落地（`AttributionDiagnosticsViewModel` + `DiagPage` 服务诊断 + 目标条「归属诊断」）**：① 新增归属诊断视图模型（`NetLens.UI`）：`RefreshCommand` 经 `GetAttributionDiagnosticsUseCase` 只读刷新平台 / 抓包路径 / 组件可用性 / Flow 过滤模式 / 计数 / TopFlows 快照与建议；`ExportDiagnosticsCommand` 经 `DiagnosticsService` 导出脱敏诊断包（JSON，先写临时文件再原子替换，取消/异常/写入失败均写可读状态）；`OpenComponentGuideCommand` 输出组件指南文本；`AttachExportPathPicker` / `AttachComponentGuide` 由宿主注入对话框；订阅 `CaptureScopeChanged` / `CaptureStateChanged` 只跟踪活动/最近会话并提示「点击刷新」，不自动扫描会话数据。② 目标条增 `OpenAttributionDiagnosticsCommand` / `OpenAttributionDiagnostics()`（经 `AttachDiagnosticsOpener` 打开或刷新诊断页；未接入/成功/异常均有可读状态）。③ `DiagPage` 重写：顶部工具栏（刷新诊断 / 导出诊断包 / 组件指南 + 状态文本）、服务诊断区（6 组件状态标签、未归属率/流归属表/范围外丢弃/未解析丢弃/ETW 兜底/保留与 Pending 溢出 6 计数格、建议列表）与流归属表快照表（`FlowKey` / PID / 实例 / 来源 / 置信度 / 更新）；未接入或未刷新时给出空态引导。④ `MainWindow` 接线：进入诊断页自动刷新、刷新按钮先刷新诊断再刷新库、导出保存对话框（`.json`）、组件指南提示弹窗、目标条右侧「归属诊断」chip、关窗卸载委托；`AppComposition` 注册视图模型并注入 `ShellViewModel.AttributionDiagnostics`。
> - **v3.58**：**应用选择器候选字段落地（发布者 / 可见窗口 / 管理员提升）与真实过滤**：① 选择器条目 `AppCandidateVm` 增 `Publisher` / `HasWindow` / `IsElevated` 与展示文案 `PublisherText`（读不到为“发布者未知”）/ `WindowLabel`（有窗口·无窗口）/ `ElevationLabel`（管理员）；② `AppPickerViewModel` 保留最近查询结果：`OnlyWithWindow` 经 `ListCapturableAppsQuery.OnlyWithWindow` 过滤（刷新后生效），`IncludeBackground=false` 本地按 `HasWindow` 过滤并保留勾选与目标生成，`FilterNote` 改为如实说明“按是否有可见顶层窗口近似前台/后台、不读取窗口标题与前台焦点”；`SelectWindowCommand` 仍为“仅选该应用”；③ `AppPickerDialog` 切换「仅前台窗口」即刷新，候选条目改为两行（首行名称/实例/系统·管理员·有窗口标签，次行发布者/路径）。
> - **v3.59**：**目标条独立「含未来实例」chip · 版本对齐**：① 应用抓包目标条在「含子进程」右侧新增独立 chip，文案「含未来实例：开/关」（`FutureInstancesToggleText`，选中态高亮），点击 `ToggleFutureInstancesCommand` → `ToggleFutureInstancesAsync`：开 = 全部目标按应用身份归一（固定实例转身份、同 AppId 去重），关 = 身份目标按当前运行实例固定为 `pid:<PID>`（多实例全保留）；任一身份目标无运行实例则整体拒绝并提示，排除项与含子进程开关保留；开关不持久化。② 文档地图与版本对齐架构主文档 v3.59；CLI 侧 `capture --app-id` / `--exclude-app-id` / `--scope-file` 属边界能力，界面无新增页面。
> - **v3.60**：**规则面板接入真实规则存储与试跑**：① 拦截器 / 修改器 / 回复器 / 重定向 4 面板改为经 `RuleService` 读写真实规则存储（保存 / 启停 / 上下移 / 删除 / 热加载），新规则当场分配 Id，失败与拒绝原因以中文写入状态栏；② 表单与规则双向映射收进 `RulePanelMapping`（拦截器 → `breakpoint`、修改器 → `rewrite-request`、回复器 → `mock-response`、重定向 → `redirect`）；③ 新增「试跑当前会话」：经 `TrafficQueryService` 读取当前会话事务（最多 500 条）评估启用规则，刷新「命中」列并给出去重摘要，只评估不改真实流量；④ 顶部横幅保留「转发侧断点 / 改写 / 自动应答 / 连接目标改写尚未接入」，不伪造已生效；⑤ 4 个规则面板的门控键统一为 `rules`（`Features` / `Modules` 同步），不再显示「需要模块 automation」。
> - **v3.61**：**发送器 / HTTP 发送器面板落地真实发送**：① `composer` 组两个面板不再是「能力未启用」空页——`ComposerPanel` 注入 `IPacketSender`（TCP / UDP）与 `ReplayService`（明文 http），表单校验收进 `ComposerInput`（方法 / URL / 头 / 体；传输 / 目标 / Hex 载荷 / 次数 / 间隔），失败原因中文写在状态行；② 发送后显示 成功次数 / 失败次数 / 字节数 / 耗时 / 目标端点，域名走 DNS 解析（优先 IPv4），超时 30 秒；③ 状态行如实标注「不回抓响应」「https 请走代理抓包」「原始帧 Raw 未实现」；④ `Features` 增 `composer` / `http-composer`，组合根注入 `IPacketSender` 与 `ReplayService`，面板按 Id 惰性创建并保留上次输入；⑤ 循环次数与间隔仅对 TCP / UDP 开放，HTTP 发送器固定单次。
> - **v3.62**：**请求直接回包生效 · HTTP 发送器响应查看 · 微信环境条与关联流量**：① 回复器面板产出的 `mock-response` 规则在明文 HTTP 转发侧命中即直接回包（`IRequestBlocker` / `RuleRequestBlocker`，记 `PRX-2005`，未命中 fail-open 照旧转发并记 `PRX-2004`）；② `ComposerPanel` HTTP 发送状态行改为展示响应码 / 原因 / 字节数与正文预览（`ReplayService` 同连接「写请求 → 读响应」，响应头 ≤16 KB、正文 ≤64 KB、读等待 5 秒）；③ `WeChatPage` 增顶部环境条、「关联流量」工具条按钮与关联卡片（时间 / 方法 / URL / 状态 / AppID / 版本，无 Referer 不猜归属）；④ 服务层新增 `AiProviderRegistry` / `PromptRedactor` / `RedactingAiEngine`，Provider 设置界面与断路器仍待做；⑤ 面板工作台落地现状：20 面板中 15 个为真实内容（详情 / 封包 / 主页 / 流量统计 / 封包比对 / 日志 / 工具箱 / 解码器 / 取值器 / 发送器 / HTTP 发送器 + 拦截 / 修改 / 回复 / 重定向 4 个规则面板），其余 5 个（API / WebHook / 转发器 / MCP / 更新）按能力与模块门控显示原因与下一步。细节见主文档 v3.62。
> - **v3.63**：**API / MCP / 更新 3 个门控面板落地真实内容**：① 服务层新增 `NetLens.Services.LocalServices`（`LoopbackHttpListener` 回环单请求 HTTP、`LocalApiService` 3 个只读 GET 端点 `/api/v1/health` · `/api/v1/tools` · `/api/v1/version` + 可选 Token（`Authorization: Bearer` / `X-Api-Token` / `?token=`，只回 `HasToken`，新 Token 仅显示一次）+ 最近 50 条请求日志（不记载荷与查询串）、`McpServerService` POST `/mcp` JSON-RPC 2.0（`initialize` / `notifications/initialized` / `ping` / `tools/list` / `tools/call`，3 个只读工具 `netlens_health` / `netlens_tool_catalog` / `netlens_run_tool`）+ `McpConfigExporter` 生成 `mcp.json` 片段）；② UI 新增 `ApiViewModel` / `ApiPanel`（端口 1024–65535、仅回环默认开、关闭需显式确认、启停、Token 生成 / 复制 / 清除、端点目录、Python / C# 示例（不含 Token）、请求日志）、`McpViewModel` / `McpPanel`（启停、连接地址、工具清单、`mcp.json` 复制、本地帮助）、`UpdateViewModel` / `UpdatePanel`（版本 / 渠道 chips Stable·Beta·Nightly、检查更新、生成计划、回滚最近、热插拔组件表；版本源未接入时如实显示「版本源不可用」）；③ `WorkspacePanelCatalog` 的 `Features` / `Modules` 增 `api` / `mcp` / `update`，面板工作台 20 面板中 **18 个真实内容 + 2 个门控**（WebHook / 转发器）；④ 组合根显式注册 `LocalApiService` / `McpServerService` 并注入 `PanelWorkbenchViewModel`；新增 `LocalServicesTests`（5）与 `LocalServicePanelsTests`（5）。细节见主文档 v3.63。
> - **v3.64**：**AI 模块工程落地 · AI Provider 设置面板**：① 新建 `NetLens.Modules.Ai`（`AiModule` 描述符 `ai` 可选懒加载、`AiProviderCatalog` 4 个内置 Provider、`OpenAiCompatibleProvider` 调 `{BaseUrl}/chat/completions` 且失败返回 `FromAi=false` + `AI-2001`、`AiToolRegistry` 只读工具注册表）；② 服务层新增 `AiProviderSettingsService`：持久化 `config/ai-providers.json`（地址 / 模型 / 当前选择，不含 Key）、API Key 只写 `ISecretStore` 且只回布尔、校验 `ai.invalid_base_url` / `ai.unknown_provider` / `ai.invalid_model` / `ai.invalid_api_key`、`AskAsync` / `TestAsync` 经 `AiEngineRouter` 降级离线并写 `AI-2001`；③ UI 新增 `AiProviderViewModel` / `AiProviderPanel`（Provider 列表、配置表单、Key 保存 / 清除、设为当前 / 关闭 AI、测试连接、说明），面板工作台增 `ai` 面板（System 组）——22 面板中 19 真实内容 + 2 门控（WebHook / 转发器），`Features` / `Modules` 增 `ai`，`AppComposition` 注册 `AiModule` 与 `AiProviderSettingsService`；④ 测试：新增 `AiProviderSettingsTests`（5）与 `AiProviderPanelsTests`（2），`PanelWorkbenchViewModelTests` 改 22 面板并断言 `ai` 可用，架构测试纳入 `Ai` 模块；Services 476、UI 142、Architecture 22 全绿，Release 0 代码警告，`doc-lint` 通过。细节见主文档 v3.64。
> - **v3.65**：**WebHook / 转发器面板落地真实内容（面板工作台 21/21）**：① 服务层新增 `NetLens.Services.Automation.AutomationService`（包装 M21 互斥门 / WebHook / 转发器 / 规则存储：启停、测试、接管域、一键恢复内置规则、规则 CRUD / 排序 / 批量启停 / 导入导出、状态快照，`config/automation.json` 原子持久化）；② UI 新增 `WebHookViewModel` / `WebHookPanel`（接口地址校验、启动 / 停止（目标未配置禁用）、测试回调并展示响应（失败标注 `HOK-2001`）、接管域与让位规则、一键恢复内置规则、规则表增删启停排序、本地静态帮助）与 `ForwarderViewModel` / `ForwarderPanel`（启用 / 停止、并发数 1–16 与队列上限 ≤100000 校验保存、测试转发、规则表增删启停排序 / 全选与批量启停删除 / JSON 导入导出、丢弃计数只读、本地静态帮助）；③ `WorkspacePanelCatalog` 的 `Features` 增 `webhook` / `forwarder`、`Modules` 增 `automation`，`PanelWorkbenchViewModel` 增可选 `automation`，`AppComposition` 注册 `AutomationGate` / `AutomationBudget` / `WebHookDispatcher` / `ForwarderDispatcher` / `InMemoryAutomationRuleStore` / `AutomationService` 与 `AutomationModule` 并注入，`PanelWorkbenchPage` 接入两面板（22 面板全部真实内容）；④ 测试：新增 `AutomationTests`（6）与 `AutomationPanelsTests`（4），`PanelWorkbenchViewModelTests` 改断言 `webhook` / `forwarder` 可用；Services 482、UI 146、Architecture 23、Kernel 73 全绿，Release 0 代码警告，`doc-lint` 通过。细节见主文档 v3.65。
> - **v3.66**：**AI 续做（断路器 / 助手引擎 / 内置只读工具 / `ManageProvidersUseCase`）**：① 模块 `NetLens.Modules.Ai` 新增 `AiCircuitBreaker`（连续失败 3 次打开 30 秒，冷却后自动半开、成功清零），`AiEngineRouter` 打开期间不调用 Provider 直接降级离线并记 `AI-2001`，`AiProviderSettingsService` 持有断路器并暴露 `IsCircuitOpen` / `ResetCircuit` 与 `AskAsync(AiQuestion)`；② 服务 `AssistantEngine`（问 / 解释包 / 诊断 / 总结 / 生成过滤建议，诊断始终返回离线启发式结论）与 8 个内置只读工具（`AiToolCatalog.RegisterDefaults`：会话概览 / 搜索包 / 包详情 / 流列表 / HTTP 事务 / 追踪流 / 统计 / 过滤建议）；③ 应用层新增 `ManageProvidersUseCase`（保存 / 测试 / 切换 / Key / 断路器重置）与 `AiProviderDto`，`AppComposition` 注册断路器 / 工具注册表 / 助手引擎 / 用例；④ 界面 `AiProviderPanel` / `AiProviderViewModel` 不变（仍经服务直连），面板工作台 21/21 真实内容不变；⑤ 测试：新增 `AiAssistantTests`（9），Services 500、UI 146、Architecture 23 全绿，Release 0 代码警告，`doc-lint` 通过。细节见主文档 v3.66。
> - **v3.67**：**应用层与领域服务补齐（`ComposerService` · `PacketCompareService` 上移 · 发送 / 方案 / 比对用例）**：① 服务层新增 `NetLens.Services.Replay.ComposerService`（校验传输 / 主机 / 端口 / Hex 载荷 / 次数 1–1000 / 间隔 0–600000，解析 IP 或 DNS，组装 `SendPlan` 委托 `IPacketSender`，发送方案 CRUD 与 `config/composer-schemes.json` 原子持久化）；② `PacketCompareService` 从 UI 内部类上移为 `NetLens.Services.Codec.PacketCompareService`（`Compare` / `Page` / `DiffPage` 公开，`ComparePanel` 复用）；③ 应用层新增 `ManageSenderSchemesUseCase` / `SendPacketsUseCase` / `ComparePacketsUseCase` 与 `SenderSchemeDto` / `SendResultDto` / `DiffBlockDto` / `PacketCompareDto`；④ `ComposerPanel` 改经 `ComposerService` 发送 TCP / UDP，`PanelWorkbenchViewModel` 增可选 `Composer`，`AppComposition` 注册服务与 3 个用例；⑤ 测试：新增 `ComposerAndCompareTests`（4），Services 504、UI 146、Architecture 23 全绿，Release 0 代码警告，`doc-lint` 通过。发送方案管理 UI 与规则 / 取值器 / 统计 / 本地服务用例仍为后续。细节见主文档 v3.67。
> - **v3.68**：**插件装载器（M15）落地（无界面改动）**：`NetLens.Kernel` 增 `PluginPermissions` / `PluginQuota` / `PluginState.Unloaded` / `PluginExtension` / `IPluginRegistration` / `IPluginEntry`，`IPluginHost` 增加载 / 卸载 / 重载 / 授权 / 启停 / 失败上报；`NetLens.Modules.Plugins` 落地可卸载 `PluginLoadContext`、`PluginRegistration`（LIFO 回滚）、`DeclarativePluginLoader`、权限门控与 `plugin-grants.json` 持久化、单飞加载、失败自动禁用；`LogEvents` 登记 `PLG-1001`–`1003` / `PLG-2001`–`2003` / `PLG-3001`。插件设置页与 `ManagePluginsUseCase` 仍为后续，面板工作台 21/21 不变。细节见主文档 v3.68。
> - **v3.69**：**包知识助手模块（M18）落地（无界面改动）**：新增 `NetLens.Kernel.Contracts.KnowledgeContracts`（`PacketTrait` / `TraitMatch` / `KnowledgeArticle` / `KnowledgeQuery` / `KnowledgeAnswer` / `LearningPath` / `IPackTraitCatalog` / `IPackKnowledgeBase` / `IKnowledgeProvider` 等）与 `NetLens.Modules.Knowledge`（内嵌 `kb/*.json` 离线知识库、`PacketTraitCatalog` 规则匹配、`KnowledgeAssistant` 五模式离线问答、`OfflineAnswerComposer`、`KnowledgeCitationVerifier`、`KnowledgeGapRecorder`）；知识面板 / 字段悬停 / CLI 命令仍为后续，面板工作台 21/21 不变。细节见主文档 v3.69。
> - **v3.93**：**F299 批量视图集合落地（UI 层）**：新增 `BatchObservableCollection<T>`（`ObservableCollection<T>` 子类，33 ms ≈ 30 Hz 合并通知：尾部 `Add`/`AddRange` 合并为一条多元素 `Add`，插入/删除/覆盖/移动/清空/`ReplaceAll` 合并为一条 `Reset`，`Flush()` 冲刷尾批，`FlushInterval` / `HasPendingNotifications` / `MutationCount` / `FlushCount` 可观测，`TimeSpan.Zero` 为立即模式）；`CaptureViewModel.Packets` 接入并在 `PollAsync` / `ApplyDisplayFilterAsync` 用 `AddRange` + `Flush` 整批提交；§30.2 表新增「集合」行；新增 `BatchObservableCollectionTests` 7 项 + `CaptureViewModelTests` 1 项，全量 **1156/1156**。留白：其余视图集合未切换、尾批依赖显式 `Flush`。
> - **v3.94**：**F74 WebHook 外部决策接入（UI 补「决策测试」入口）**：`WebHookPanel` 新增「决策测试」按钮（`WebHookViewModel.TestDecisionAsync` → `AutomationService.DecideWebHookAsync`），发送固定样例请求摘要 `{"event":"netlens.webhook.decision","method":"GET","url":"http://example.com/","host":"example.com","path":"/","query":""}` 并读回 `{"decision":"allow|deny"}`：拒绝 / 放行写「外部决策：拒绝 / 放行（HTTP 状态码）」，无法识别或超时写「回落内置规则（RUL-2006）」；帮助文本补充决策测试说明；代理明文 HTTP 转发侧同步接入决策闸（拒绝回 403、放行让内置规则让位、回落走内置规则，命中记 `HOK-1002`，见主文档 §4.4 / v3.94）。
> - **v3.98**：**F199 抓包中网卡增减（热更新）**：目标条网卡 chips 的点击语义按会话状态分档——**未抓包**时仍是启动前多选（至少保留一张）；**抓包中**点击 chip 直接热增删该采集源（`CaptureViewModel.ToggleInterfaceDuringCaptureAsync`：先切选中态，再经 `UpdateCaptureInterfacesUseCase` 落到服务层；成功状态行回显「已加入 / 已移除采集网卡：名称 · 会话 N · 已有包与序号不变（当前 M 张）」，失败回滚 chip 选中态并回显「失败：加入 / 移除采集网卡：原因」）；抓包中**最后一张**不可取消（点击无效，服务层另有 `capture.multi.last_interface` 兜底，避免会话被静默结束）；应用模式与非抓包态不触发热更新，只改启动前选择。已采到的包与序号不因增删而改写，热加入源若时间戳落后已释放游标按迟到包追加队尾。无新增页面元素。
> - **v3.107**：**抓包工作台参考 easytshark 补齐流量趋势与表头排序**：① 视图栏右侧新增最近 60 秒流量趋势条（`TrafficTrendStrip`：每秒一柱、柱高按该秒字节数归一峰值，悬停显示峰值读数），右侧计数文本追加当前「N 包/s · 吞吐」；数据来自 `TrafficTrend.Build`（按包时间戳归桶、固定 60 秒窗口、空秒补零、晚于 now 归末桶）。② 数据包表（时间 / 源 IP / 源端口 / 目的 IP / 目的端口 / 协议 / 大小 / 信息）与会话表（端点 1 / 端点 2 / 进程 / 应用协议 / 开始 / 包·字节 / 域名信息）表头可点击排序：带 `SortKey` 的列显示 ▲ / ▼，同列点击切换升序 → 降序 → 取消，排序仅视图（不改数据与序号）；排序态刷新以整表替换呈现，行序未变时不重建。测试 `TrafficTrendTests` 7 项 + `TrafficSortTests` 9 项，全量 1263/1263。
> - **v3.108**：**全链路 UI 实机测试（三通道）后的交互修复与一致性补齐**：① 列表行右键菜单可达（`Ui.AttachContextMenu` 以 `handledEventsToo: true` 接收被 `ListBoxItem` 选中吞掉的右键，通道页 / 会话管理包表 / Web 事务行弹出「复制 URL · 复制包号 · 查看详情 · 改包 / 封包… · 在追踪流中查看」）。② 清空 / 筛选后工具栏「已捕获 · 已显示」即时刷新（`CapturePage` / `TxnWorkbenchPage` 发 `DisplayedCountChanged`，`MainWindow` 在通道页刷新）。③ 会话管理搜索结果点击联动详情坞（当前页行完整选中；不在当前页用 `LastInspectedDetail` 组最小行填充头部与协议树 / 字节）。④ 进入会话管理自动刷新会话列表（`OnShown`）；非通道页页脚 / 状态栏通道标签沿用最近一次抓包通道（`LastCaptureChannel`），不再一律显示「网卡通道」。⑤ 改包对话框：应用 / 代理会话点「封包发送」即提示回抓不会命中及替代方案（「发送改后字节」配合本地监听），回抓说明与代理模式措辞统一。⑥ 应用模式不继承网卡 BPF（按应用抓包不再被残留 BPF 滤成 0 包）；日志落点队列排空即刷盘（日志尾部不再缺行）。全量 1265/1265。
> - **v3.109**：**UI 原型同步（网卡 / 应用左侧列表 + 抓包列表列宽可调与横向滚动）**：`docs/ui-prototype/netlens-ui-platforms.html` 升 v3.10。① **网卡 / 应用改为左侧列表**：目标条横向 chips 移到工作台左侧 264 px 的 `.picker`（网卡多选至少保留 1 张、主选 = 最后选中；应用支持搜索、已选置顶、PID / 路径副行；标题 + 数量 + 刷新 + 空态），目标条只留两行摘要（目标 / 次级统计）+「隐藏列表 / 显示列表」折叠开关 + 入口 chip（`toggle-picker` / `picker-refresh` / `nic-pick`）；Web 代理条与其他面板不变。② **抓包列表表头可调列宽 + 超宽横向滚动**：网卡四视图、应用 / Web 四视图与批量解码表头右缘加拖拽手柄（`.col-resize`，最小 36 px，双击恢复默认，列宽按表键写入 `state.colWidths` 并在重渲染保持）；表格宽度 = 列宽之和且 `min-width:100%`，超过容器时 `.pkt-list` 横向滚动（滚动条常显可拖，`render()` 同时恢复 `scrollLeft`）。③ **验证**：`channels.check.js` / `toolbox.check.js` / `wechat.check.js` 全绿，`node --check` 全量脚本通过；无头 Chrome 实测网卡列表 4 行、目标条摘要与折叠、列宽 64→144 px（表宽 992→1072）、应用搜索「微信」只剩 1 行、双击恢复 64 px，控制台 0 报错。
> - **v3.110**：**UI 原型同步（全工作台面板横向滑动与溢出提示）**：`docs/ui-prototype/netlens-ui-platforms.html` 升 v3.11。① **数据包 / 列表面板**：统一 `.pkt-list / .dock-body / .dlg-body / .pk-list / .detail / .diag / .wx / .wx-table-wrap / .binv-pane / 移动端滚动区` 的滚动条为 12 px 可见轨道 + 可拖 thumb（移除 Chromium 121+ 会屏蔽自定义滚动条的 `scrollbar-width`），数据包表超宽时横向滚动条明显可见；`render()` 末尾按实际溢出给容器加 `.hx` 并监听 `resize` 刷新。② **所有面板按内容展开不挤压**：功能坞 / 弹窗 / 微信（差异·关联）/ 移动端面板内 `.tiny-table / .mini-table` 改 `width:max-content; min-width:100%; table-layout:auto` 且单元格不再省略截断，超出由所在面板横向滑动；`.targetbar / .sessbar / .statusbar / .toolbar / .dock-foot / .nic-views / .nic-subs` 允许横向滚动（隐藏滚动条，菜单栏保持 `overflow:visible` 以免裁剪二级菜单）；修复 `base.css` 拆分残留的 `<style>` 标签，使 `*{box-sizing:border-box}` 生效、输入框不再撑出假溢出。③ **拖动平移与滚轮**：溢出容器（`.hx`）支持鼠标 / 笔按住横向拖动（位移 >4 px 进入平移并吞掉松手 click，列宽手柄 / 输入框 / 按钮 / 链接不参与，触摸走原生滚动）；仅横向溢出且无纵向滚动时滚轮转为横向滚动。④ **验证**：三个原型自检全绿，`node --check` 全量脚本通过；无头 Chrome 实测 1280 / 1000 宽下数据包列表 `scrollWidth 992 > clientWidth 439`、拖动表头 / 行平移 140→240 px 且选中包不变、点击行仍选中 #1039、协议分层坞拖动 110 px、列宽拖拽 64→114 px 与双击恢复、会话管理弹窗表格不挤压、移动端面板可横滑；`node tools/doc-lint.js` 通过。
> - **v3.111**：**UI 原型同步（整体视觉现代化 + 网卡工作台对齐 easytshark + 应用 / Web 工作台对齐 FatbeansCreater）**：`docs/ui-prototype/netlens-ui-platforms.html` 升 v3.12。① **整体**：外壳栏 / 规范面板 / 窗口阴影 / 工具栏 / 筛选 / 表格选中与异常行 / 滚动条统一收口为更简洁的现代布局（去掉目标条上的占位搜索框，搜索与筛选由各工作台内的真实控件承担）。② **网卡工作台（easytshark）**：左侧分组导航（数据包：全部 / ARP / ICMP / ICMPv6；通信会话：TCP / UDP / DNS / HTTP / SSL·TLS / SSH；进程分析；统计分析：IP / 协议 / 国家，均带实时计数）；过滤表达式输入框 +「查找」+ 快捷表达式 chips（支持协议关键字 / `tcp.port == 443` / `ip.addr == …` / `host contains …` / `&&` 组合，纯函数 `nicExprMatch` / `nicQueryFilter`）；数据包表列改为 序号 / 时间 / 源 IP + 归属地 / 源端口 / 目的 IP + 归属地 / 目的端口 / 协议 / 长度 / 信息 / 操作（`nicPageSlice` 分页：共 N 条 · 页码 · 每页 50/100/200 条）；底部协议解析树 + Hex/ASCII 字节面板（可收起，固定取原始帧）；状态栏改为 数据包总数 / 总字节数 / 显示 / 网卡；右侧功能坞改为可收起抽屉（工具栏「工具」或菜单选面板展开）。③ **应用 / Web 工作台（FatbeansCreater）**：主工具栏按通道分化（配置 F4 / 目标进程 / 启动 / 停止 / 挂机 / 重开 / 清空 / 断点 + 快捷工具 工具箱·取值器·重定向·封包比对·日志·AI-MCP）；列表页签「封包列表 | 批量解码」；快捷筛选行（全部 / 发送 / 接收 / TCP / UDP / HTTP / HTTPS / WS·WSS / GET / POST / 正常放行 / 已拦截 / 已修改 / 已发送 / 重定向 / 已转发，`workPkts()` 增 HTTPS / WS 判定）；封包列表列改为 序号 / 备注 / 时间 / 进程（Web 为来源）/ 协议 / 方法 / 访问地址（主机 + 路径）/ 状态 / 数据长度 / 归属或加密；底部列表筛选条（生效条件 chip 点击移除 + 清空 + 已选中字节）；功能坞顶部图标页签行（`dock-tabs`）；状态栏改为 当前配置 · 已捕获 / 已显示 / 已拦截 / 已修改 / 已发送 · 已选中字节。④ **验证**：三个原型自检全绿，`node --check` 全量脚本通过；无头 Chrome 实测 1600 / 1280 宽与亮 / 暗主题：网卡 14 个分组导航项、12 列表头、分页条、协议树 4 节点 + 8 行字节、过滤表达式 `tcp.port == 443` 命中 9 条且输入焦点保持、功能坞抽屉 23 页签可开关、应用页 16 个快捷筛选与列表筛选条联动、Web 页 10 列、移动端 9 张包卡渲染，控制台 0 报错；`node tools/doc-lint.js` 通过。
> - **v3.112**：**UI 原型同步（图标轨导航 + 合并顶栏 + 列表隐藏图标 + 系统进程对话框 + 应用 / Web 对齐网卡分类过滤）**：`docs/ui-prototype/netlens-ui-platforms.html` 升 v3.13。① **外壳与布局简洁化**：左侧导航收为 64 px 图标轨（图标 + 9.5 px 标签 + 通道采集点 + 悬停提示：抓包工作台 / 应用抓包 / Web 抓包 / 归属诊断 / 微信小程序 / 会话 / 配置）；旧「会话条 + 目标条 + 筛选栏 + 菜单栏」合并为单行 42 px 顶栏（会话 + 目标摘要 + 右侧图标入口：捕获过滤 / 代理设置 / 列表显示隐藏 / 配置中心）；主工具栏只保留当前通道最常用的采集动作，右侧固定六组面板二级菜单（弹层 `.pmenu-pop.pop-fix` 以 `position:fixed` 定位，不被工具栏横向滚动裁剪）；去掉重复计数与快捷工具堆叠。② **左侧列表可隐藏**：网卡 / 应用列表标题行加操作图标（应用为获取进程＋ / 刷新 / 隐藏，网卡为刷新 / 隐藏），顶栏也有同一开关；隐藏后收成 34 px 细轨（展开图标 + 数量徽标），列表区宽度让给表格（网卡表格 746 → 940 px）。③ **系统进程对话框**：应用页工具栏「获取进程」/ 应用列表「＋」打开 `procs` 对话框——顶部进程总数 / 运行中数量 / 更新时间 +「重新获取」；搜索（进程名 / PID / 路径 / 用户）+ 分组 chips（全部 / 桌面应用 / 后台进程 / 系统服务 / 已选，带计数）+ 全选当前 / 全选全部 / 清空；列表按类别分组，行内展示图标 / 名称 / 运行中标签 / 可执行文件路径 / PID / 用户 / 内存；点行即多选，底部回显已选并「开始定向抓包（N）」；`APPS` 扩至 19 项（新增 `kind` / `path` / `user` / `mem`，纯函数 `procKindOf` / `procFilterList`）。④ **应用 / Web 工作台对齐网卡**：`renderTxnWs(mode)` 改为与网卡同构——左侧分组导航 `TXN_NAV`（请求分类 / 应用会话或域名会话 / 统计分析 / 拦截改写队列，带实时计数）+ 过滤表达式条（`txnExprTerm` / `txnExprMatch` / `txnQueryFilter`：`method == POST` · `host contains X` · `status == blocked` · `pid == 7312` · `len >= 1000` · `&&` 组合）+ 快捷 chips + 命中计数 + 批量解码 / 工具入口 + 分页条（`txnPage` / `txnPageSize`）+ 底部请求详情面板（可收起）+ 生效筛选列表筛选条；请求表字段优化：应用 10 列 序号 / 时间 / 进程（图标 + 名称）/ PID / 方法（彩色标签）/ 协议 / 访问地址（主机加粗 + 路径弱化）/ 状态 / 大小 / 备注（归属质量移入详情面板与「按应用」视图），Web 10 列 序号 / 时间 / 来源 / 方法 / 协议 / 访问地址 / 状态 / 大小 / 加密 / 备注，列宽按 1600 视口收窄不横向滚动。⑤ **验证**：三个原型自检全绿，`node --check` 全量通过；无头 Chrome 实测 1600 / 1280 宽与亮 / 暗主题：图标轨 7 项、顶栏 42 px、网卡列表 4 行且可隐藏为 34 px 细轨（表格宽 746 → 940）、过滤 `tcp.port == 443` 命中 9 条且输入焦点保持、应用页 10 列 9 行无横向溢出（746 = 746）、进程对话框 19 行 / 三组 10·5·4 / 搜索 chrome 剩 1 行 / 切「系统服务」4 行、`method == GET` 命中 4 条 + 列表筛选条、菜单弹层 `position:fixed` 命中测试通过、功能坞 25 页签可开关、Web 页 10 列 4 行、移动端 12 卡片，控制台 0 报错；`node tools/doc-lint.js` 通过。
> - **v3.113**：**UI 原型同步（现代设计规范对齐：中性画布 + 层级收敛 + 交互反馈 + 命令面板 Ctrl+K）**：`docs/ui-prototype/netlens-ui-platforms.html` 升 v3.14。调研基准：Linear 2026 界面刷新（「不为未赢得的注意力而竞争」「结构应被感知而非被看见」）、Raycast 设计系统（键盘优先 / 紧凑列表 / 中文不小于 12px 正文）、Vercel Geist 色阶（1–3 背景 / 4–6 边框 / 9–10 文字）、JetBrains Islands（圆角分区 / 活动项一眼可辨）、Proxyman / Reqable / Wireshark（列表 + 详情 + 检查器、主题跟随）。① **外壳去噪**：原型画布由蓝紫双径向渐变改为中性炭底 `#0A0B0D` + 极弱单色顶光，舞台 / 规范面板 / 分段控件 / 主题按钮改中性灰阶；修复外壳分段控件被窗口 `.win .seg` 覆盖为浅色并继承 `flex:1` + 省略号导致「Win… / mac…」截断的问题（窗口分段控件限定 `.win .seg`）。② **窗口内层级**：图标轨背景与主区同底（`--tk-bg`）退后、仅选中项用主色浅底 + 左侧强调条、标签 10px，采集点描边同步；表头加 0.2px 字距；窗口内键盘焦点统一 2px 主色描边（行 / 命令项内描边）；纯图标按钮补 `aria-label`、当前页补 `aria-current="page"`。③ **交互反馈**：弹窗 / 应用选择器 / 命令面板 / 工具二级菜单短促进入动效（`fadeIn` / `dlgIn` / `cmdkIn` / `popIn`），`prefers-reduced-motion` 降级；表格空态统一为图标 + 说明块（`emptyCell`，覆盖网卡 / 应用 / Web 的 8 处空态）。④ **命令面板（Ctrl/⌘+K）**：顶栏搜索图标或快捷键打开 `.cmdk` 浮层，统一搜索三类命令（跳转页面 / 打开当前通道面板 / 常用动作：开始与停止抓包、捕获过滤、获取系统进程、代理设置、会话管理、配置中心、切换主题、展开与收起功能坞）；↑/↓ 选择、Enter 执行、Esc 关闭，输入框焦点与选中项重渲染后保持；空搜索显示图标 + 提示。⑤ **验证**：三个原型自检全绿，`node --check` 全量通过；无头 Chrome 实测 1600 / 1280 与亮 / 暗：外壳分段控件为深色且不截断、图标轨与主区同底、命令面板 38 项分 3 组、搜索「进程」剩 2 项、↓ 后 Enter 打开系统进程对话框（19 行）、搜索「web」Enter 跳 Web 页（通道同步）、过滤无命中显示图标空态、主题命令切换暗色成功，控制台 0 报错；`node tools/doc-lint.js` 通过。
> - **v3.114**：**UI 原型同步（主题三态 + 强调色预设 + WCAG 对比度自检 + 命令面板扩展与最近使用）**：`docs/ui-prototype/netlens-ui-platforms.html` 升 v3.15。① **主题三态**：`state.themePref`（light / dark / system）+ `resolveTheme()` / `cycleTheme()`（`js/core/ui-kit.js`）；外壳「主题」按钮按 亮色 → 暗色 → 跟随系统 循环并提示下一态；`system` 跟随 `prefers-color-scheme` 并监听 `change` 重渲染，`?theme=system` 直达；`state.theme` 为解析后的实际主题，令牌注入仍单点（`applyTokens`）。② **强调色预设**：`ACCENT_PRESETS`（`js/data/tokens.js`）7 档——平台默认 + 海洋蓝 / 靛蓝 / 青碧 / 琥珀 / 玫红 / 紫罗兰，每档亮暗各一套 `accent` / `accentFg` / `accentSoft` / `accentText` / `selected`；`tokensOf(platform, theme, accent)` 只覆盖 accent 系列令牌；外壳色点（`syncAccentPick`）一键切换并标出当前项，`?accent=teal` 直达，≤1100px 隐藏。③ **对比度自检（WCAG AA）**：`js/pages/spec.js` 新增 `contrastRatio()` / `contrastRows()`——对当前令牌（含强调色预设；半透明令牌先叠到底色）实时计算 6 组前景 / 背景比值（正文 / 背景、正文 / 表面、次要文字 / 背景、主按钮文字 / 主色、强调文字 / 浅底、选中行 / 正文），徽标分 AA（≥ 4.5）/ 大字（≥ 3）/ 不足（< 3）；规范面板同时显示主题偏好与当前强调色名。④ **命令面板扩展**：常用动作 10 → 19 项（挂机、重新开始、清空当前会话、新建 / 保存 / 导出会话、显示与隐藏左侧列表、切换批量解码、打开字节查看器、主题三态切换等），总数 47 项；空查询把最近执行的 5 条置顶为「最近使用」分组（`state.cmdRecent`），搜索按「标题前缀 > 标题包含 > 关键字」相关度排序。⑤ **验证**：三个原型自检全绿，`node --check` 全量通过；无头 Chrome 实测：外壳栏 57px 单行（品牌 360 + 平台 / 页面分段 + 主题 + 7 个色点）、主题循环 亮 → 暗 → 跟随系统（模拟 prefers-color-scheme: dark 时解析为暗色）、切青碧后 `--tk-accent #0D9488` / `--tk-selected #D2EEE9` 且规范面板对比度重算（主按钮 3.74 大字、强调文字 4.79 AA）、命令面板 47 项 / 3 组、搜「导出」首项「导出当前会话」、执行后「最近使用」置顶 2 条、批量解码切到 batch 表、`?theme=system&accent=violet` 直达暗色 + 紫罗兰，6 端 × 亮暗 12 组对比度自检全部出值，控制台 0 报错；`node tools/doc-lint.js` 通过。
> - **v3.115**：**UI 原型同步（令牌对比度按 WCAG AA 校正 + 命令面板最近使用跨刷新保留）**：`docs/ui-prototype/netlens-ui-platforms.html` 升 v3.16，令牌源 `design/tokens/platform-tokens.json` 升 **v3.0**。① **令牌对比度校正（唯一来源 + 原型副本同步）**：亮色主题压深次要文字与主色，使正文 / 次要文字 / 主按钮文字全部 ≥ 4.5 : 1——Linux `muted #6A737D → #656E78`、`accent #3584E4 → #1C71D8`；macOS `muted #6E6E73 → #636368`、`accent #0A84FF → #0071E3`、`accentText #0060DF → #0058C4`（`accentSoft` / `selected` 同步改为 `rgba(0,113,227,…)`）；iOS `muted #8E8E93 → #6B6B70`、`accent #007AFF → #0062CC`、`accentText #007AFF → #0052AD`（`accentSoft` / `selected` 同步改为 `rgba(0,98,204,…)`）。暗色主题保留各端高亮主色（Linux `#3584E4`、macOS / iOS `#0A84FF`、HarmonyOS `#3D7DFF`）而把 `accentFg` 改为深色（`#08182E` / `#06182E` / `#00173D`），与 Windows 暗色（`#4CC2FF` + `#00263D`）、Android 暗色（`#D0BCFF` + `#381E72`）同一手法；强调色预设「青碧」亮色主色 `#0D9488 → #0F766E`。② **新增令牌对比度自检** `docs/ui-prototype/tests/contrast.check.js`：逐键校验 `js/data/tokens.js` 副本与 `platform-tokens.json` 一致，六端 × 亮暗 6 组前景 / 背景与 7 档强调色预设（亮暗各 3 组）全部 ≥ 4.5 : 1，并断言 `tokensOf` / `accentPreset` 的覆盖与回落行为。③ **命令面板最近使用跨刷新保留**：`state.cmdRecent` 初值改由 `loadCmdRecent()` 从 `localStorage`（键 `netlens.cmdRecent.v1`，最多 5 条、过滤非字符串）读取，`runCmdk()` 更新后 `saveCmdRecent()` 写回；`localStorage` 不可用（`file://` 受限或自检环境）时静默降级为会话内。④ **文档同步**：§23.6 主色 Accent 表更新为校正后亮色主色并补令牌 v3.0 说明；§29.14 表格补「令牌对比度」一行、更新「状态」与「对比度自检」行，验收追加第 9、10 项。⑤ **验证**：四个原型自检全绿（`channels` / `toolbox` / `wechat` / `contrast`），`node --check` 全量通过；无头 Chrome 实测：六端 × 亮暗规范面板对比度自检 72 组比值全部为 AA（最低 Linux 亮色强调文字 / 浅底 4.56、HarmonyOS 亮色次要文字 4.52，iOS 亮色次要文字 2.92 → 4.75），切青碧后主按钮文字 3.74 大字 → 5.47 AA；命令面板执行命令后刷新页面，最近使用仍置顶保留；`node tools/doc-lint.js` 通过。
> - **v3.116**：**桌面客户端按原型 v3.16 完整复刻（新增 §29.15）**（代码：`src/NetLens.UI`）。原型定稿后桌面端按同一套外壳尺寸、令牌与交互重写外壳与三张工作台，不再维护第二套视觉：① **外壳**：`ShellMetrics`（图标轨 64 / 顶栏 42 / 工具栏 38 / 状态栏 28 / 选择列表 228、折叠 34 / 功能坞 256 / 圆角 8·4·6）、`MainWindow` 重写为「64px 图标轨（brand + 三通道条目带采集点 + 会话徽标 + 配置）+ 42px 合并顶栏（会话按钮 + 目标摘要两行 + 通道专属图标入口 + 搜索 + 列表显隐 + 配置 + 主题三态 + 7 档强调色点）+ 38px 单行工具栏（网卡 / 应用 / Web 三套 + 右侧 7 组面板二级菜单 Popup）+ 28px 状态栏（计数 + 代理 / API / WebHook / MCP 服务开关）+ 左侧 228px 选择列表（网卡 / 应用，可折叠为 34px 细轨）+ 右侧 256px 可收起功能坞（22 面板图标页签 + 详情 +「在面板工作台中打开」）」；② **主题**：`UiTheme` 增 `Overlay` 令牌与 7 档强调色预设（平台默认 + 海洋蓝 / 靛蓝 / 青碧 / 琥珀 / 玫红 / 紫罗兰，各 5 个 accent 令牌），亮暗令牌与原型 `tokens.js` 一致，强调色落盘 `%LOCALAPPDATA%/NetLens/ui-accent.txt`，主题三态循环后重建窗口并保留位置；③ **工作台**：新增 `ShellChrome.cs`（`ShellUi.IconButton/Pill/VSep`、`ShellToolButton`）、重写 `WorkbenchChrome.cs`（`GroupNav` 136px 分组导航卡片、`PagerBar` 分页脚）、`FilterBar.cs`（查询行：搜索图标 + 过滤表达式 + 查找 + 快捷 chips + 共 N 条 + 工具 / 批量解码）、`CapturePage.cs`（网卡 easytshark 布局 + 分页 + 底部 236px 检查面板 +「字节面板」）、`TxnWorkbenchPage.cs`（应用 / Web 布局 + 10 列请求表 + 批量解码表 + 底部列表筛选条 +「详情面板」）；④ **命令面板**：新增 `CommandPalette.cs`（Ctrl+K，52 项 = 跳转页面 10 + 面板 22 + 常用动作 19，分组标题 + 相关度排序 + 最近使用置顶 5 条并写 `ui-cmd-recent.json`）；⑤ **验证**：`dotnet build NetLens.UI -c Release` 0 警告 0 错误，`NetLens.UI.Tests` 212 / `NetLens.Architecture.Tests` 31 全绿，实机逐页截图核对三通道、非通道页、命令面板、功能坞、折叠细轨、亮暗主题与强调色，`node tools/doc-lint.js` 通过。
> - **v3.117**：**桌面客户端 MVVM 重构（前后分离：View → ViewModel → 用例 | UI 服务）**（代码：`src/NetLens.UI`，新增 §30.9）：① **外壳视图模型**：新增 `ShellChromeViewModel`（约 1650 行，承载图标轨、合并顶栏、单行工具栏与七组面板菜单、状态栏、左侧选择列表、右侧功能坞与命令面板的全部状态 / 命令 / 投影；实现 `IDisposable`，`RecreateRequested` 通知视图重建窗口）及 `ChannelPickerViewModel`、`CommandPaletteViewModel`；② **工作台视图模型**：新增 `CaptureWorkbenchViewModel`（三视图分组导航 + 分页 + 四表投影 + 排序 + 检查面板 + 详情 / 备注委托）与 `TxnWorkbenchViewModel`（应用 / Web 双通道复用，由 `WorkbenchViewModels` 组合持有；列表筛选、批量解码、右键菜单项、统计维度切换），并以 `PagerViewModel` / `FilterBarViewModel` 抽出分页与查询行；③ **视图瘦身**：`MainWindow` 由 2502 行收敛为纯视图（构造改为 `MainWindow(ShellChromeViewModel, UiServices)`，`BindChrome()` 只做属性 → 控件写入与点击转发；保留 `RunSafeAsync` / `CopyAsync` / `SaveBytesAsync` / `ExportPacketPayloadAsync` / `OpenFollow` / `OpenModify` / `AddShortcut` / `ToggleDock` / `Recreate` 兼容转发供其余 20 个面板页使用；实现 `IDisposable`），`CapturePage`、`TxnWorkbenchPage`、`FilterBar`、`CommandPalette`、`WorkbenchChrome`（`GroupNav` / `PagerBar`）全部改为构造注入视图模型，绑定统一经 `BindingScope`（`Watch` 立即应用并订阅、窗口关闭统一退订）；④ **服务层**：新增 `ShellCommandService`（窗口级后台动作：异常兜底 `RunSafeAsync`、复制 / 保存 / 导出、清空确认、应用选择器、追踪流 / 改包窗口、主题与强调色切换，`AppearanceChanged` 事件）；`UiServiceContracts.cs` 追加 3 个外壳级契约 `IAppPickerDialogService` / `IShellWindowService` / `ICommandRecentStore`（不引 Avalonia，不计入 §30.3 的 13 个框架级服务）及实现 `AppPickerDialogService` / `ShellWindowService` / `JsonCommandRecentStore`；`UiTheme` 增 `IsDark`；`AppComposition.RegisterUiServices` 追加 7 项注册，`App` 改为 `new MainWindow(ShellChromeViewModel, UiServices)`；⑤ **验证**：`dotnet build NetLens.UI -c Release` 0 警告 0 错误，`NetLens.UI.Tests` 212 / `NetLens.Architecture.Tests` 31 全绿（含 `UiViewModels_ExposeNoAvaloniaOrArcTypes` / `UiServiceContracts_ExposeNoUiFrameworkTypes` / `UiServiceImplementations_DoNotReferenceModules` / `ShellPages_AllRoutedToPageRoots`），实机核对三通道切换、命令面板（Ctrl+K）、功能坞开关、分组菜单 Popup、亮暗主题与强调色重建、查询行输入；`node tools/doc-lint.js` 通过。
> - **v3.118**：**桌面端数据包面板表头按规范对齐（网卡 12 列 / 应用 10 列 / Web 10 列）**（代码：`NetLens.UI`）：① **网卡数据包表**（`CapturePage` / `CaptureWorkbenchViewModel`）：新增独立的「源归属地」「目的归属地」两列（显示 `IpGeo.Region`，悬停给出「国家 · 归属地」）与「操作」列（小按钮「会话」）；点「会话」经 `OpenFlow` 切到通信会话视图的「全部」分类并记录所属会话键（`FlowFocusKey`），页面随后在会话表选中并滚动到对应行、底部详情面板联动该会话首包；手动切换视图 / 分类清除高亮；列序为 序号 / 时间 / 源 IP / 源归属地 / 源端口 / 目的 IP / 目的归属地 / 目的端口 / 协议 / 长度 / 信息 / 操作。② **应用请求表**：按规范 10 列 序号 / 时间 / 进程 / PID / 方法 / 协议 / 访问地址 / 状态 / 大小 / 备注（新增 `PacketRowDto.Pid` 列，无归属时为「—」；移除列表中的「归属」列，归属质量仍在详情面板与「按应用」视图）。③ **Web 请求表**：10 列 序号 / 时间 / 来源 / 方法 / 协议 / 访问地址 / 状态 / 大小 / 加密 / 备注（「进程」列按规范更名为「来源」）。④ **通用表格**：`Ui.TableList` 增可选 `onListReady`（把「选中并滚动到指定行」委托交给页面，供「会话」跳转高亮）；新增 `CaptureWorkbenchViewModelTests` 1 项（`OpenFlow` 切到 flow / all 并写入 `FlowFocusKey`，`SelectView` 清除），全量 1266/1266；实机截图核对网卡 12 列（抓包数据行显示归属地与「会话」按钮；点击跳转高亮并联动详情）与应用 / Web 10 列（PID 显示进程号、Web 第三列为「来源」）。留白：公网 IP 归属地仍走 `GeoOf` 离线兜底显示「未收录」（NIC-3001），离线 GeoIP 库接入另案（见任务清单）。
> - **v3.119**：**离线 IPv4 国家归属地库接入（公网 IP 归属地补齐）**（代码：`NetLens.Modules.Knowledge` / `NetLens.UI` / `tests` / `tools`）：① `GeoIpDatabase`（`NetLens.Modules.Knowledge.Geo`）内嵌 `geo/iptoasn-country-ipv4.geo`（iptoasn-country，PDDL-1.0，225130 条区间 / 240 码，gzip 382 KB），首次访问解压为只读数组二分查找（零分配），`CountryNameZh` 提供 240 码中文国名（中国香港 / 中国澳门 / 中国台湾按全称）；② `TrafficAnalysis.GeoOf` 公网 IPv4 返回 `IpGeo(code, 中文国名, 中文国名, "geo")` 并按地址做 4096 条有界缓存，无分配 IPv4 解析；回环 / 私有 / 组播 / 链路本地与 IPv6 判定不变，IPv6 公网与未收录地址仍按 NIC-3001 显示「未知 / ??」；③ `GeoCell` 悬停国家与归属地相同时不重复拼接；国家统计改为真实国家（如 中国（CN）、美国（US））；M18 预算 160 → 560 KB，应用启动后台预热；④ 测试 +5（知识模块 3 / UI 2）并更新旧 `GeoOf` 用例，全量 **1271/1271**；实机抓包见公网 IP 归属地 `CN 中国`、`US 美国`、`SG 新加坡` 与国家统计 5 项；留白：仅国家粒度、IPv6 公网未收录、库不热更新。
> - **v3.120**：**包详情拆为独立窗口 + 启动恢复上次详情**（与主文档 v3.110 同一批次）：网卡通道页与会话管理页不再内嵌详情坞，改用独立 `PacketDetailWindow`（标题「包详情」，关闭仅隐藏、主窗口关闭才真正销毁），入口收敛为工具栏「包详情」按钮与包行右键「查看详情 / 查看二进制与文本…」；新增 `UiDetailMemory`（`%LOCALAPPDATA%\NetLens\ui-detail.txt`，`会话ID|包ID|开`）记上次选中的包与开窗状态，启动时切到会话管理页并按记忆恢复选中行与详情窗口；应用 / Web 工作台与面板工作台仍保留内嵌详情坞。
> - **v3.121**：**全链路审计实测（第二轮）与两处默认路径修复（规则面板文案 · 日志句柄）**（代码：`NetLens.UI` / `NetLens.Kernel` / `NetLens.Modules.Proxy` / `tests`）：① **规则面板文案纠偏**：拦截器 / 修改器 / 回复器 / 重定向四个面板的横幅原一律写「转发侧改写 / 自动应答尚未接入」，与代理链路实际接线不符（`HttpProxyServer` 已接 `IRewriteEngine` 与 `IRequestBlocker`）——修改器改为「请求头 / 响应头改写已生效（HTTP/1.1 与解密后 HTTPS，同主机且不改正文；跨主机或改正文跳过并原样转发）」，回复器改为「命中本规则直接回发响应、不建上游连接」，拦截器 / 重定向仍如实写未接入；保存回执去掉「转发侧改写尚未接线」尾巴。② **日志句柄释放**：`CompositeLogSink` 实现 `IDisposable` 并逐落点隔离异常地透传释放——原先 `LogPipeline.Dispose` 只释放「本身可释放」的落点，包裹在内的 `FileLogSink` 句柄滞留到 GC，进程内删除日志目录偶发 `IOException`（`CaptureWorkbenchViewModelTests.SelectPacket_DoesNotOpenDetailPanel` 间歇失败的根因）；新增 `LoggingPipelineTests.Pipeline_Dispose_ReleasesWrappedFileSinkHandle` 回归（管道释放后可独占打开并删除日志目录）。③ **握手失败可诊断**：MITM 客户端握手失败日志补异常消息（原只记类型名），便于区分吊销检查 / 证书未信任等原因。④ **实测**：CLI 三通道（`import samples/demo.pcap` 会话 22 · 网卡 `--iface 6 --duration 12` 会话 23 / 5444 包 + pcapng 导出 · `--proxy 8899` 会话 32 / 连接 3 解密 2 / 事务 3，HTTPS 请求响应体解码正常）；UI 启动无异常，`ui-detail.txt` 写「1|1|1」后启动自动重开「包详情」窗口；全量 **1300/1300**。留白：curl（Schannel）默认吊销检查对本机根 CA 签发的叶子证书报 `CRYPT_E_NO_REVOCATION_CHECK`（`--ssl-no-revoke` / 浏览器 / .NET 客户端正常），叶子证书不内置 CRL / OCSP，属已知限制。
> - **v3.122**：**归属地显示升级为「省 · 市 · 运营商」**（代码：`NetLens.Modules.Knowledge` / `NetLens.UI`）：离线库升级 NLG2（554093 条区间 / 58873 条地点串，gzip 1.9 MB，来源与格式见主文档 v3.112）后，`TrafficAnalysis.GeoOf` 的 `IpGeo.Region` 由「国家中文名」改为地点串拼接（`省 · 市 · 运营商`，空段跳过，全空退回国家名），数据包表归属地列、端点单元格悬停、会话表与国家统计读同一字段；本地（`LAN` / `MC`）与未收录（`??`，NIC-3001）展示不变；IPv6 公网仍为「未知 / ??」。
> - **v3.123**：**拦截器断点等待队列落地 + 拦截器 / 重定向横幅改为如实描述已接入范围**（代码：`NetLens.UI` / `NetLens.Modules.Rules` / `NetLens.Modules.Proxy`，与主文档 v3.113 同一批次）：① **断点等待队列**：拦截器面板在操作行与规则表之间新增队列区（`RuleService.ActiveBreakpoints` 快照，`DispatcherTimer` 1.5 s 轮询、`Root.IsEffectivelyVisible` 为假时跳过；无暂停时整条隐藏），每项显示「摘要（已等 Ns，Ns 后自动放行）」+「放行」（`ResumeAsync`，按原请求转发）/「中止」（`AbortAsync`，代理回 403），失败经统一 `RunAsync` 提示，队列随下一轮轮询自动收起；面板根 Grid 行定义按面板切换（拦截器 `Auto,Auto,Auto,Auto,*,Auto`，其余不变）。② **横幅口径**：拦截器由「断点尚未接入」改为「命中断点规则的明文 HTTP 请求在转发前暂停，等队列放行或中止（5 分钟自动放行）；解密后的 HTTPS 中继不做请求级暂停、改正文不支持」；重定向由「连接目标改写尚未接入」改为「命中规则的请求改连到『重定向至』，HTTP 转发与 CONNECT 隧道均生效，原 Host 头与 SNI 不变；只改 TCP 目标、不做 https→http 降级」；类注释同步。③ **文档**：§26.4.3 / §26.4.9 落地现状与队列行改为已接入口径（放行 / 中止两动作，取代原「放行 / 丢弃 / 改后放行 / 批量放行」），审计报告 §4 G7 随之关闭。
> - **v3.125**：**拦截器横幅口径跟随「keep-alive 全量暂停」更新**（与主文档 v3.115 同一批次）：① 横幅改为「明文 HTTP 请求与解密 HTTPS 的每个请求（按 Content-Length / chunked 分帧，keep-alive 逐请求生效）都会在转发前暂停；HTTP/2 解密分支与协议升级后不暂停，改正文不支持」；② 队列交互不变（放行 / 中止、1.5 s 轮询、面板不可见时跳过、5 分钟自动放行）；③ §26.4.3 落地现状同步为「逐请求分帧」口径：同一 keep-alive 连接上连续请求会依次出现在等待队列里，中止只影响被中止的那个请求（连接随之关闭），此前已完成的请求响应不受影响。
> - **v3.124**：**拦截器横幅口径跟随「断点接入 HTTPS 解密」更新**（与主文档 v3.114 同一批次）：① 拦截器横幅改为「明文 HTTP 请求与解密 HTTPS 每个连接的首个请求在转发前暂停，等队列放行或中止（5 分钟自动放行）；keep-alive 后续请求与 HTTP/2 不暂停，改正文不支持」；② 队列交互不变（放行 / 中止、1.5 s 轮询、面板不可见时跳过、5 分钟自动放行）；③ §26.4.3 落地现状同步为「明文 HTTP + 解密 HTTPS 首个请求」口径。
> - **v3.126**：**协议工具箱历史条目补「现状」提示（仅文档，无代码与界面变化）**：v3.42 条目里「30 项可执行 / 7 项规划中」是当时的发布口径，后续版本已把剩余 7 项补齐，故在该条就地加历史口径提示——`ProtocolToolCatalog` 当前 **37 项全部 `Implemented=true`**（源码复核：30 + 7 两段声明，无 `false`），阅读以 37/37、规划 0 为准；历史条目本身不篡改。对应架构审计报告 §46（G6 关闭）。
> - **v3.127**：**桌面客户端按原型 1:1 复刻（右键菜单 + 二进制与文本查看器）**（代码：`NetLens.UI` / `NetLens.Services` / `tests`）：① **右键菜单自绘与原型顺序**：`ContextMenuView` 改自绘 `Popup`（`.ctx-menu.win` 尺寸 / 图标 / 右对齐快捷键 / 禁用原因 / 分组线 / 插件分组标题 / 键盘导航 / 高度自适应滚动），`BuildRows` 纯函数按原型排成包行 22 项、载荷选区 10 项；`PacketContextMenu` 不再裁剪能力缺口，改为 `WithPageCapability` 置灰并写明原因，新增 `LoadCurl`（`HttpCurlBuilder`）、`ToggleBookmark`、`FilterApp` 能力与 `acme.tls-tools` 插件 provider（`TlsToolsContextMenuProvider`，非 TLS 禁用于「非 TLS 会话」），会话页补按协议筛选。② **二进制查看器按 `.binv` 重构**：`PacketDetailWindow` 780×566；`DetailDock` 字节视图改为头部带 / 浅底工具带 / 查找带 / 两行表头表 / 底部带；新增「格式化 · 2 位+空格」宽松 / 紧凑开关（`HexDumpFormatter.Spaced` + 紧凑列宽 / 标尺 / 映射，选区按字节保持）；`HexTextView` 字号 11.5 / 行高 20 / 14px 内边距 / 表头底色与分隔线，修复单击字节无法形成选区（原写入零宽选区）。③ **测试**：新增 `PrototypeParityTests` 与 TLS provider 用例；Debug / Release **1324/1324**，实机截图核对菜单与查看器，`node tools/doc-lint.js` 通过。
> - **v3.128**：**自适应布局 + 书签存储 + 应用维度过滤 + acme.tls-tools 证书链/PEM 导出 + 内嵌坞紧凑高度**（代码：`NetLens.Kernel` / `NetLens.Modules.Storage` / `NetLens.Modules.Filtering` / `NetLens.Services` / `NetLens.Application` / `NetLens.UI` / `tests`）：① **自适应布局**：`Ui.BuildColumns<T>` 改为按权重分配星号列（`StarUnitWeight = 120`），`Ui.TableList` 横向滚动改 `Auto`（列最小宽仍放不下时退化横滚，避免直接裁掉尾列）；`MainWindow.UpdateDockWidth` 详情坞 36% 封顶、`UpdatePickerWidth` 选择器 20% 夹 170–228、`BuildToolbar` 左组改 `WrapPanel` 换行；`FilterBar` chips 横向滚动 + 滚轮横滚；`LibraryPage.BuildLeftPanel` 重写为 13 行 Grid（`leftHost` 固定 300 宽替代 `leftScroll`）；`TxnWorkbenchPage.UpdateInspectHeight` 矮窗（`height < 600`）36% 夹 140–220；`PanelWorkbenchPage` 列权重化（`1*,4.2*`、`1.1*,3.2*`）。② **书签存储**：schema v4 新增 `packet_bookmarks(packet_id PK, created_at_ns, FK → packets ON DELETE CASCADE)`；新增 `IBookmarkStore` / `SqlitePacketBookmarkStore`（单连接 + 锁，切换事务先删后插、缺包 `KeyNotFoundException`）/ `PacketBookmarkService`（校验、错误映射、`BIN-1006`）/ `ManagePacketBookmarksUseCase`；`PacketMenuData.IsBookmarked` + `PacketMenuHooks.ToggleBookmark: Func<Task<bool?>>`，三页面右键先查状态再 `ToggleAsync`，`PacketBookmarkUi` 统一提示（`BIN-1006`，成功/失败中文通知），替换原置灰「添加书签」。③ **应用维度过滤**：`BuiltInFilterFields` 增 `app.name` / `app.id` / `app.pid` / `app.path`（读 `PacketOwnership`）与协议存在性字段 `icmpv6` / `websocket`；`TxnFilter` 增 `app` / `app.name` / `app.pid` / `app.path`（`app.id` 仅显示过滤器）；新增 `FilterExpressionBuilder.ByApp` / `ProtocolKeyword`（`Http1→http`、`Http2→http2`、`Http3→http3`、`Tls→tls` 等映射 + 字符串转义），右键「按应用筛选 / 按协议筛选」写入显示过滤器表达式并应用。④ **acme.tls-tools 插件本体**：新增 `TlsCertificateChain.Parse` / `ToPem` 与 `TlsCertificateInfo`（扫描 TLS 1.2 / 1.3 Certificate 握手记录，`X509CertificateLoader` 解析主题 / 颁发者 / 序列号 / 有效期 / 签名算法 / 公钥 / SAN / CA / SHA-256 指纹 / PEM）；新增 `TlsCertificateChainWindow`（证书卡列表、复制 PEM、导出 PEM…）；`PacketContextMenu` 的 `acme.tls.chain` / `acme.tls.export-pem` 改为真实解析与 `SaveTextFileAsync` 导出（`BIN-1007`，无证书 / 仅加密握手时中文提示，不再提示插件未安装）；`MainWindow` 新增 `Bookmarks` 与 `SaveTextFileAsync`。⑤ **测试与复核**：新增 `BookmarkAndTlsToolsTests`（5 项）、`SqliteStorageTests` 书签级联用例、`EvaluationTests` 应用归属过滤、`TxnFilterTests` 应用维度过滤、`PacketContextMenuTests` 书签 / TLS 能力与 `FilterExpressionBuilder` 用例；全量 **1334/1334**（UI 测试 258），实机复核书签切换、按应用筛选、TLS 证书链窗口与复制 PEM，`node tools/doc-lint.js` 通过。
> - **v3.129**：**字节查看器「重组流」来源接入**（代码：`NetLens.Kernel` / `NetLens.Services` / `NetLens.Application` / `NetLens.UI` / `tests`）：① **服务层**：`PacketBinaryViewService.ResolveReassembledStreamAsync` 取代 `Unavailable` 占位——经 `PacketInspectionService` 新增的 `internal Store` / `Pipeline` 按 `PacketQuery(FlowId)` 分页读同流包，用 `NetLens.Modules.Flows` 的 `TcpStreamTracker` 逐段重放 `TransportPayload.TryReadTcpSegment` 读出的 TCP 段（与 `FollowStreamService` / `TcpReassembler` 同一 `dataSeq = Sequence + (IsSyn ? 1 : 0)` 口径），正向 / 反向各自成流（0 = 该方向流起点），保留窗口上限 `MaxReassembledStreamBytes = 1 MB`（`AppendCapped` 总长照累加、缓冲封顶）；目标包贡献区间按 32 位回绕安全差值 `unchecked((int)(dataSeq - baseSeq))` 定位，乱序（`OutOfOrder`）/ 重传 / 缺口数（`Gaps.Count`）/ 超限 / 反向在 `SourceNote` 逐条标注，无流归属 / 非 TCP / 无会话 / 无流包记录 / 读不到 TCP 段 / 纯控制段空载荷按 B4 返回 `Unavailable` + 中文原因。② **契约**：`ByteRegionKind` 新增 `PacketContribution`（重组流来源标「本包」区间）；`GetWindowAsync` 对自定义分区走 `ClipRegions` 裁剪到当前窗口、取代协议分区 `BuildRegions`；`ByteWindow` 与 `PacketHexDto` 新增 `int? FocusOffset`（来源建议聚焦的来源内偏移，重组流 = 本包贡献起点），`GetPacketHexUseCase` 透传。③ **界面**：`DetailDock` 来源下拉「重组流」解禁（删除 `ReassembledStream => (false, "尚未接入")`）；图例 `本包` 用 `AccentSoft` 色块；`LoadHexAsync(applyFocus)` 在换包 / 换来源 / 首次进字节页时应用 `FocusOffset`——不在当前窗口先按 `WindowStartFor` 翻到含该偏移的那一窗（递归仍带 `applyFocus`），在窗内则经 `Dispatcher.Post(…, DispatcherPriority.Background)` 等新转储布局完成后 `ScrollToRow` 滚到本包起始行（否则会被旧 Extent 钳回）；手动翻窗（`ShiftWindowAsync`）与备注跳转（`SelectNoteAsync`）不带 `applyFocus`，不把用户拉回聚焦窗。④ **测试与实机**：新增 `ReassembledStream_ReplaysOutOfOrderAndRetransmittedSegments_MarksContributionAndNotes`（乱序 / 重传 / 反向 / 分窗裁剪 / `FocusOffset`）与 `ReassembledStream_NonTcpAndControlSegments_ReturnReasonWithoutBytes`；`TransportPayload_…` 与 `ToolUseCaseTests.PacketHex_…` 中重组流断言由「不可用」改为「可用」（非 TCP / 空载荷才不可用）；Release 全量 **1336/1336**（较 v3.128 的 1334 +2；UI 258 / Services 658），构建 0 警告 0 错误。实机复核（Windows 桌面）：`samples/demo.pcap` TCP 包 #1 切「重组流」得 `流内偏移 0x0000（73 B，正向，0 = 流起点） · 流总长 73 B`、图例 `本包 · 0x0000–0x0048（73 B）`；DNS 包 #2 显示「仅 TCP 流支持重组流（UDP 为数据报，无重组流）。」；6×1200 B 流第 6 包（贡献 0x1770）切「重组流」自动翻到 `窗口 0x1000–0x1C1F` 并滚到行 119（`00000770`，即本包起始行），图例 `本包 · 0x0770–0x0C1F（1200 B）`（图例偏移相对窗口起点）；点「◀ 上窗」回到 `窗口 0x0000–0x0FFF` 且不跳走；`node tools/doc-lint.js` 通过。
> - **v3.130**：**包详情区与协议树视觉改版**（代码：`NetLens.UI` / `tests`，纯视图层，无契约与行为变化）：① **头部卡片**：`DetailDock` 协议树视图头部改为 30px 主色浅底图标 + 14.5 号「包 #N」标题 + 协议 / 结论 / 方向三枚胶囊（外边距 6）+ 描边胶囊「复制详情」（新增 `copy` 矢量图标）；元信息改为 `SurfaceAlt` 描边圆角键值卡（左列 时间 / 长度 / 结论，右列 流 / 方向 / 专家，列间 1px 竖线；时间 / 流 / 长度用等宽字，结论按语义着色——放行绿 / 改包琥珀 / 拦截·丢弃红，专家非零时琥珀色加粗）。② **页签与树工具条**：「协议树 / 字节」改胶囊页签（`TabChip` + `StyleTab`：激活 `AccentSoft` 底 + `AccentText` 半粗字，非激活仅悬停给中性底色；树视图与字节视图两处头部同步）；树面板改为白底 1px 描边圆角卡 + 浅底头部带，右侧新增统计「N 个协议 · M 个字段[ · K 条专家]」（`ProtocolTreeView.Count` 纯函数）与带 `expand` / `collapse` 矢量图标的「全展开」「全折叠」小胶囊，坞宽 < 430px 自动隐藏统计避免挤压。③ **协议树结构化渲染**（`ProtocolTreeView`；`ProtocolTreeRow` 增 `Field` / `Expert` DTO 引用，`Flatten` / `Text` 纯文本列格式不变）：协议节点行整行可点击折叠（悬停 `Hover` 底色）、矢量箭头按展开态旋转 90°（叶子节点 4px 圆点占位）、过滤名徽标按协议层级取色（`LayerKey`：链路 `TagSlate` / 网络 `TagBlue` / 传输 `TagAmber` / TLS·QUIC `TagPurple` / 应用 `TagGreen`）、标题半粗 + 摘要弱化 + 右侧 `off N · len M` 等宽元信息；字段行保留可选中文本（`SelectableTextBlock` + `Inlines`：过滤名 `AccentText` 半粗、` = ` 弱化、值加粗、`（中文名，类型，off=… len=…）` 9.5 号弱化），层级缩进 13px 并画 1px 导线，文本起点与节点徽标左对齐；专家行按严重级着色（错误 `Bad` / 警告 `Inf` / 提示 `Hi` / 对话 `Unk`：低饱和 tint 底 + 胶囊标签 + 同色系可选中文本）；回落纯文本改 `Muted` 色。④ **测试与实机**：`ProtocolTreeViewTests` 新增 `Flatten_CarriesFieldAndExpertDto_ForStructuredRendering`、`Count_WalksWholeTree_IgnoringCollapseState` 与 `LayerKey` 14 组映射；Release 全量 **1352/1352**（较 v3.129 的 1336 +16），构建 0 警告 0 错误。实机复核（Windows 桌面 780×566 详情窗，`stream-big.pcap` 会话 #4 包 #6）：初开默认展开 `eth` / `ip`、`tcp` 折叠；点击 `ip` 节点行整行折叠（箭头 `▾`→`▸`、悬停底色）；「全展开」25 字段全显且统计显示「3 个协议 · 25 个字段」；切「字节」页签胶囊激活态正确、切回树保留折叠状态；`node tools/doc-lint.js` 通过。
> - **v3.131**：**UI 原型占位按钮全部接线为真实交互（原型升 v3.17）**（原型：`docs/ui-prototype`，客户端代码不变）：① **桌面标题栏**：Windows 最小化 / 最大化 / 关闭真实生效——最小化收成标题条并给「还原窗口」，最大化铺满舞台（再点还原），关闭后舞台显示「已关闭」占位并可重新打开；Linux 主菜单与 macOS 搜索图标改开命令面板（等价 Ctrl+K），macOS 分享导出当前过滤为 HAR（本地生成，仅元数据与请求行，不含载荷 / 凭据）。② **右键菜单 13 项**：书签切换落回包对象并在列表序号后显示 ★；「复制为 curl」复用工具箱生成器（授权头脱敏、不发起请求）；按应用 / 按协议筛选写入 `state.filter`（再点取消，与其它维度叠加）；追踪流打开功能坞「追踪流」；导出所选包为单条 HAR；添加备注与改包草案按通道打开字节视图 / 改包面板（网卡 `editpkt` · 应用 `modifier` · Web `webrewrite`）。③ **详情动作条**：添加备注 → 字节视图、改包草案 → 改包面板；AI 分析保留提示并写明「需配置模型 · 原型未建模」。④ **移动端**：顶栏搜索展开输入框按序号 / 协议 / URL / 应用过滤（`data-role="m-query"`），iOS 分段「全部 / 已归属 / 未归属」真实筛选（Exact + High / Inferred + Unknown），Android · HarmonyOS「更多」弹出底部动作表，诊断导出为 JSON 快照下载。⑤ **面板导出**：协议分层的「复制表格」与专家信息的「导出」改为真实剪贴板 / 文本下载（取 `.dock-body` 纯文本）。⑥ **验证**：新增 `docs/ui-prototype/tests/buttons.check.js`（静态校验 200 个 `data-act` 全部有处理器，并断言应用 / 归属 / 搜索筛选与 HAR / 诊断快照行为），五个原型自检全绿；无头 Chrome 实测标题栏三键、书签 ★ 增删、移动端搜索过滤（显示 33 / 33 → 9 / 38）与「更多」动作表，控制台 0 报错。
> - **v3.132**：**UI 原型演示数据扩量（原型升 v3.18：网卡 203 包 / Web 48 事务 / 应用 100 包 / 微信 15 条流量）**（原型：`docs/ui-prototype`）：① **网卡**：`js/data/packets.js` 新增 `NIC_FLOW_TPL`（15 个流模板：Chrome ×2 / 微信 ×2 / 钉钉 ×2 / Edge / VS Code / SSH / 更新服务 / OneDrive + mDNS / DNS / ARP / ICMPv6 无主 4 类）与 `genNicSeed(188)`，序号 1048–1235 保序递增、时间与源端口单调、归属 `exact` / `high` / `inferred` / `unknown` 与状态 `pass` / `blocked` / `modified` / `sent` 按分布铺开，尾部追加 3 条迟到包（复用序号 + `lateMs`，验证 A9 水位归并），网卡会话 12 → **203 包**；② **Web**：`WEB_FLOW_TPL`（HTTP/2 微信 GET / POST、WebSocket 钉钉、HTTP/1.1 明文、TLS 1.3 CONNECT 隧道等 7 模板）与 `genWebSeed(42)`，6 → **48 事务 / 7 个域名**；③ **应用通道**由 `SEED_PACKETS` 派生（四类目标应用），9 → **100 包**，分页 / 滚动 / 列宽与「仅含目标应用」约束仍成立；④ **微信工作台** `WX_FLOW` 7 → **15 条**（只补 MMTLS / TLS / 未知，小程序仍 3 条，故「关联」分组 2 组 / 3 条与解码门禁断言不变）；⑤ **补齐偏空数据集**：`LOGS` 9 → 24 行（采集 / 归属 / 规则 / 存储 / 面板 / 转发全链路事件）、`RULE_DB` 7 → 12 条（拦截 4 / 修改 3 / 回复 2 / 重定向 2 / 转发 3）、`INTERCEPT_QUEUE` 2 → 5 条（后 3 条取自真实 `blocked` 包）、`VALUES` 3 → 6 条、`DECODERS` 5 → 8 条、`SENDER.items` 2 → 5 条；⑥ **专家信息**改为 `buildExtraExperts()` 从扩量包中挑选真实异常（拦截 / 改写 / 迟到 / SSH / NDP），ARP 条目包号改指真实 ARP 包（原 `seq:1284` 指向不存在的包，点击行无包可跳）；⑦ **自检**：`tests/channels.check.js` 与 `tests/wechat.check.js` 的硬编码数量断言改为按数据推导（网卡包数 = `SEED_PACKETS.length`、应用包数 = 四应用过滤长度、域名会话数 = 唯一主机数、拦截 / HTTP2 计数同源），五个原型自检与 `node tools/doc-lint.js` 全绿；无头浏览器实测网卡列表 221–222 条（含实时追加）、应用 / Web 工作台与微信流量表渲染正常，控制台 0 报错。
> - **v3.133**：**修复应用 / Web 工作台列表空数据（原型升 v3.19）**（原型：`docs/ui-prototype`）：① **根因**：`workPkts()`（`js/core/helpers.js`）的「按应用筛选」判断写作 `if (f.app !== 'all' && (p.app || 'unknown') !== f.app) return false;`，而 `CHANNELS[mode].filter`（`js/data/panel-data.js`）与「清空筛选」动作（`js/core/actions.js`）构造的 filter 对象只有 `dir` / `proto` / `method` / `status` 四个键——`loadChannel()` 把 `state.filter` 换成该对象后 `f.app` 为 `undefined`，`undefined !== 'all'` 成立且没有包的 `app` 等于 `undefined`，于是整片列表被剔除：应用页（100 包）与 Web 页（48 事务）都显示「共 0 条」，启动采集后新包同样不可见。② **修复**：判断改为 `if (f.app && f.app !== 'all' && …)`（缺键按「不过滤」处理，只处理这一处共享投影，不逐页打补丁）；启动 / 停止 / 挂机 / 重启与过滤表达式（`txnQueryFilter` / `nicQueryFilter`）链路本身正常，未改动。③ **回归检查**：`tests/channels.check.js` 新增三通道断言——默认筛选下 `workPkts().length === PACKETS.length`（nic 203 / app 100 / web 48）、写入 `filter.app = 'chrome'` 后只剩 chrome 包（nic 29 / app 29 / web 21），并把 `js/core/helpers.js` 纳入自检加载清单。④ **实测**：应用页 100 条 → 点「启动」5 秒后 116 条（新包正常入队）→「停止」生效；Web 页 50 条 → 过滤表达式 `method == GET` 后 31 条；控制台 0 报错；五个原型自检与 `node tools/doc-lint.js` 全绿。
> - **v3.134**：**动态抓包模拟（原型升 v3.20）**（原型：`docs/ui-prototype`）：① **模板同源**：`js/core/capture-engine.js` 删除自带的 8 条 `ENGINE_TEMPLATES` / `ENGINE_WEB_PROTOS` / `engineAppPool()`，改由 `engineTemplates()` 按通道取 data 层流模板——网卡 `NIC_FLOW_TPL` 全量（含 mDNS / DNS / ARP / ICMPv6 无主流，`owner` 天然 `unknown`）、应用只取 `app ∈ state.selectedApps` 的流（无勾选时退化为全部有主流量、归属恒 `exact`）、Web 取 `WEB_FLOW_TPL`（HTTP/2 · WebSocket · 明文 HTTP/1.1 · CONNECT 隧道），新包与历史包来自同一批流量。② **时间接续**：`engineNextTime()` 解析当前通道数组最后一个包的 `HH:MM:SS.mmm` 并递增 12–712 ms（跨秒 / 分自动进位，解析失败回落系统时钟）——原来直接用 `engineClock()`，种子固定在 21:04 / 21:10，新包会显示成机器当前时间、看起来时间倒流。③ **速率分通道**：每轮 1–3 包（网卡，内核态全量）/ 1–2 包（应用、Web，进程与代理侧）。④ **状态分布**：新包按 5% `blocked` / 7% `modified` 产出，拦截改写队列在抓包过程中不再恒空。⑤ **默认 BPF 预设**：`NIC_CFG.bpfPreset` 由 `http`（`tcp port 80`）改为 `all`（空表达式），原型打开即见动态流量；同时给 `NIC_FLOW_TPL` 补 2 条 80 端口明文 HTTP 流（`neverssl.com` / `updates.example.com`），切回「仅 HTTP」预设时仍有包可看，被筛掉的包继续计入状态栏「BPF 过滤 N」。⑥ **自检**：`tests/channels.check.js` 新增 6.6 段——网卡 5 轮新增 > 0、URL 无 `undefined`、时间格式与种子一致且单调不减、字段完整、`filtered` 计数增长且「仅 HTTP」入队包目的端口都是 80、停止后 3 轮 0 新增、应用通道新包只属于已勾选应用、Web 新包带 scheme 或为 CONNECT；`tests/toolbox.check.js` 的 Web 协议断言改为按 `WEB_FLOW_TPL` 推导。⑦ **实测**：网卡「启动」8 秒 252 → 287 条、应用 99 → 120 条、Web 49 → 74 条，停止后不再增长；Web 列表时间 21:10:02.113 → 21:10:15.512 单调递增（非机器时钟）；五个原型自检与 `node tools/doc-lint.js` 全绿。
> - **v3.135**：**原型对齐 src 最新 UI 代码（原型升 v3.21：快捷键改键 · Toast 浮条 · 发送器次数/停止/响应查看/方案导入导出）**（原型：`docs/ui-prototype`，客户端代码不变）：① **全局快捷键改键（对齐 `UiShortcutMap` / `ConfigPage.BuildShortcutCard` / `MainWindow.RegisterShortcuts` / `UiZoom`）**：新增 `js/data/shortcuts.js`（8 条默认表与 src 同 Id / 同顺序：`sessions.import` Ctrl+O · `sessions.export` Ctrl+E · `page.refresh` F5 · `flow.follow` Ctrl+Shift+F · `command.palette` Ctrl+K · `zoom.in` Ctrl+= · `zoom.out` Ctrl+- · `zoom.reset` Ctrl+0）；配置中心「快捷键」页改为快捷键卡片——逐条「名称 / 当前手势（等宽，改键后强调色）/ 改键 / 恢复默认（未改键置灰）」+ 状态行（「共 8 条全局快捷键，全部为默认键位」/「其中 N 条已改键」），下方保留页内固定快捷键对照表（移除已迁入全局表的 F5 / Ctrl+K）；点「改键」弹出模态捕获窗（`rebind-dlg`，z 高于配置中心）：单独按修饰键忽略等待、Esc 取消、无修饰键字母数字与 Esc 与其它命令重复三路拒绝并**原位** `⚠` 提示（文案与 src `TrySet` 一致）、合法组合立即生效并把覆盖写入 `localStorage`（`netlens.uiShortcuts.v1`，重开恢复，不可用时静默降级）；`events.js` 每次按键按当前映射分发（Ctrl 与 ⌘ 等价），`shortcutRun` 真实触发会话管理 / 会话导出 / 页面刷新 / 打开追踪流 / 命令面板开关 / 六档界面缩放（0.8–1.5，`body.style.zoom`），改键后旧键位立即失效。② **Toast 浮条（对齐 `MainWindow.OnNotified`）**：`toast(msg, level)` 改为右下角堆叠宿主（`.toast-host` + `.toast-card`），最多同屏 3 条、4 秒自动移除、四级配色（info 中性 / success 绿 / warning 琥珀 / error 红），日志面板历史不变；发送器校验失败 / 改键被拒 / 停止等路径按级别提示。③ **发送器（对齐 `ComposerPanel`）**：HTTP 发送器新增「次数（1–1000）/ 间隔毫秒（0–600000）」输入与同文案校验（方法含空格、URL 非完整地址、非明文 http、头缺冒号、次数 / 间隔非整数或越界），发送改为循环模拟（进度 `i/n` → 状态行「已发送 x/n 次 / N 字节 / T ms → host；最后响应 200 OK（34 字节）：…」）、「停止」请求中止并在状态行标 `中止原因：已停止发送。`、「查看响应」打开只读窗口（`.resp-view`：目标 / 状态 / 正文 / 响应头 / 正文预览 + 复制全部）、「清空」重置表单；发送完成用 `appendSentPacket` 追加列表尾部包（修复原 `newPacket` 未定义的缺陷）；TCP 发送器方案区新增「导入… / 导出…」JSON（整批校验失败不写入、导出可回灌导入）并补次数 / 间隔校验与状态行。④ **验证**：`tests/buttons.check.js` 新增快捷键改键段（8 条默认表 · 无修饰键拒绝 · 冲突拒绝并指明占用命令 · Esc 不可绑定 · 成功改键与汇总 · localStorage 重载恢复 · 捕获流程含非法组合与 Esc 取消 · 恢复默认 · 事件匹配 Ctrl+K / ⌘+K / F5 / Ctrl+O / 裸字母不命中）；`node docs/ui-prototype/tests/*.check.js` 五个自检（208 个 `data-act` 全部有处理器）与 `node tools/doc-lint.js` 全绿；无头 Chrome 实测配置中心快捷键卡片 8 行、改键 Ctrl+Shift+Y 生效且旧键失效、冲突 / 非法拒绝、Ctrl+= 缩放 110% 与 Ctrl+0 复位、Toast 最多 3 条分级、HTTP 发送 2/2 次与查看响应窗口、停止中止原因、TCP 方案导出与发送追加包，控制台 0 报错。
> - **v3.136**：**原型 UI 层与描述层拆分（原型 v3.21 不变，客户端代码不变）**（`docs/ui-spec/` · `docs/ui-prototype/` · `tools/ui-spec.js`）：① **动因**：原型是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / `localStorage` / toast / 全量重渲染），直接读原型 JS 会把演示手法误判为客户端实现要求；按模型读代码习惯拆为「短入口 → 索引 → 字典」，稳定 ID 可 grep。② **描述层 `docs/ui-spec/`（实现前先读）**：手写入口 `README.md`（权威顺序 4 级、按任务最短路径、ID 约定、7 条红线、维护命令）、`screens.md`（6 页面 `SCR-WORKSPACE` / `SCR-APPS` / `SCR-WEB` / `SCR-DIAG` / `SCR-WECHAT` / `SCR-MOBILE`，各含区域表 / 状态与门控 / 关键 `data-act` / 防误判）、`global.md`（桌面外壳 / 平台矩阵 / 主题与缩放 / 8 条快捷键与改键规则 / 命令面板 19 动作 / Toast / 9 对话框 `DLG-CAPTURE`…`DLG-ABOUT` / 全局防误判）、`prototype-vs-src.md`（判断准则 + `MOCK-01`…`MOCK-10` 十类演示手法 → 客户端落点 + 可照抄白名单 + PR 前 6 问）、`changelog.md`（原型 v3.10–v3.21 变更自 HTML 头注释外置）；生成物 `manifest.json`（`schema: netlens.ui-spec/1`）、`panels.md`（63 面板，含客户端 23 注册面板映射与 6 个仅客户端面板）、`actions.md`（210 个 `data-act` 分 15 域：承载界面 / 客户端落点 / 规范锚点）、`fields.md`（65 个 `data-field`）——生成物只由原型抽取，不手改。③ **工具 `tools/ui-spec.js`（零依赖 Node）**：`node tools/ui-spec.js` 从原型 `js/**` 与 HTML 抽取 `PANEL_DEFS` / `data-act` / `data-field` / `data-dialog` 与 `case` 处理器生成 4 个生成物；`--check` 校验生成物与原型逐字节一致、每个原型 JS/CSS 含非规范 banner（`原型模拟层 · 非规范` / `原型样式 · 仅演示`）、HTML 头注释已瘦身并指向描述层、`docs/ui-prototype/README.md` 与 `docs/ui-spec/` 必需文件齐全、`SCR-*` / `DLG-*` 锚点与 `MOCK-01..10` 齐全。④ **原型层（UI 演示层）**：30 个 `js/**` 加非规范 banner（`tests/` 跳过）、8 个 `css/**` 加演示 banner、HTML 头注释由 19 行版本长注释改为短头（指向描述层与 `changelog.md`）、新增 `docs/ui-prototype/README.md`（`normative: false`、深链参数表、自检命令、四层关系表）。⑤ **验证**：`node tools/ui-spec.js --check` 通过（210 动作 / 65 字段 / 63 面板 / 6 页面 / 9 对话框）；原型五个自检全绿；`node tools/doc-lint.js` 通过。
> - **v3.137**：**原型 v3.22：浏览器演示控制条 + TCP 序列表模拟（客户端代码不变）**（原型：`docs/ui-prototype`；描述层：`docs/ui-spec/`）：① **演示控制条**（外壳 `sim-bar`，标注「非产品 UI」，`MOCK-11`）：暂停 / 继续模拟、单步一轮（`engineStep(true)`）、倍速 1× / 2× / 4× / 0.5×（`engineSetSpeed`：间隔 800 / 400 / 200 / 1600 ms 并重建定时器）、重置会话（`engineResetSession`：以启动快照 `SESSION_BASE` 克隆恢复当前会话、清模拟统计，历史只读会话拒绝）；状态摘要显示通道 · 采集态 · 间隔 · 本轮新增包 / 字节与 BPF 过滤数；补上缺失的 `restartCapture()`（主工具栏「重开」/ F7 / 配置中心「应用并重新开始」共用），F6 停止同步通道采集态。② **TCP 序列表模拟**（`js/data/tcp-seq.js` 纯函数，新增 §29.6.1 契约）：端点对归流、每方向首包相对序号 0、相对确认号 = 反方向连续收到字节数，FNV-1a 哈希确定性产出重传 / 乱序 / 零窗口 / 窗口更新，补缺口按连续游标交付并合并缓冲乱序段；入口为包详情、右坞面板、移动端详情抽屉与网卡底部面板「字节 / 序列表」页签（`nic-inspect-pane`），协议树 TCP 分支改用相对 Seq / Ack / 标志 / 窗口 / 载荷 / 序列标记，工具箱「序列号分析」带入当前流。③ **种子与描述层**：网卡种子补 12 个服务端回程包（203 → 215，应用通道 99 → 111），使序列表可演示双向 Ack 推进；描述层新增 `MOCK-11`、`actions.md` 215 个 / 16 域（新增 `sim` 演示控制域，客户端无对应）、`screens.md` / `global.md` 的页签与入口索引、`changelog.md` v3.22。④ **验证**：新增 `tests/seq.check.js`（确定性 / 前缀稳定 / 各标记规则 / 汇总一致 / 渲染 / 控制条引擎行为），原型六个自检全绿（buttons 209 个 `data-act`），`node tools/ui-spec.js --check` 与 `node tools/doc-lint.js` 通过。
> - **v3.138**：**原型 v3.23：面板承载面分流（内容少留右侧功能坞、内容多且复杂用弹窗）**（原型：`docs/ui-prototype`；描述层：`docs/ui-spec/`；客户端代码不变）：① **规则（新增 §26.3.1）**：内容少的面板（只读表 / 少量开关）留右侧功能坞（`dock`）；内容多且复杂的以模态弹窗（`dialog`）承载——判定五维（多行文本 / 代码 / 请求体编辑或大段输出、内部多页签、列表 + 详细编辑 / 发送 / 测试复合、并排对照、单列表格需横向滚动），原型 63 面板 = 34 功能坞 + 29 弹窗（`PANEL_SURFACE_DIALOG`，各通道功能坞页签：网卡 15 / 应用 13 / Web 10），名单见 `panels.md`「承载面」列与 `manifest.json` 的 `panels[].surface` / `counts.dockPanels` / `counts.dialogPanels`。② **统一入口与交互**：`openPanel(id)` 按 `surface` 分流（桌面 `dialog` → `state.panelDialog` 模态弹窗，否则 `dockPanel` + `dockOpen`），`data-act="panel"` / 命令面板 `panel:<id>` / `goto-panel` / 深链 `?panel=<id>` / 右键改包·追踪流 / 快捷键 `flow.follow` 全部经它；工具二级菜单对复杂面板标「弹窗」徽标（`.pm-tag`），功能坞页签只列轻量面板（`dockPanels()`），`dockPanel` 指向复杂面板时回落 `detail`；弹窗复用 `renderPanelBody(id)`（标题栏：图标 + 面板名 + 分组 + 「复杂面板 · 弹窗」小标 + 关闭；体内隐藏 `.dp-title`、`data-scroll="paneldlg"`；脚注 + 关闭），与 `state.dialog` 互斥、全局快捷键在弹窗打开时不触发（Esc 除外）、`dialog-close` / Esc / 遮罩逐层关闭。③ **移动端不生效**：无右侧功能坞与弹窗，`mobile:true` 面板从工具页以底部全屏 Sheet（`mobilePanel`）打开。④ **描述层与自检**：`tools/ui-spec.js` 抽取 `PANEL_SURFACE_DIALOG` 并生成承载面列；新增 `docs/ui-spec/prototype-vs-src.md` `MOCK-12`（`state.panelDialog` / `openPanel` 不得照抄，客户端落点为 `WorkspacePanelPlacement` + `PanelWorkbenchPage` 路由 + `IDialogService` 窗口宿主）、`global.md` §7「面板弹窗」、`screens.md` 各页功能坞 / 浮层 / 防误判、`changelog.md` v3.23；新增原型自检 `tests/surface.check.js`（109 条断言）。⑤ **验证**：原型七个自检全绿（buttons / channels / toolbox / wechat / contrast / seq / surface 共 486 条 ok）；`node tools/ui-spec.js --check`（215 动作 / 65 字段 / 63 面板 / 6 页面 / 9 对话框 + 承载面列）与 `node tools/doc-lint.js` 通过；无头 Chrome 冒烟——工具菜单「发送」组 2 项均带「弹窗」徽标、点「构造发送」打开 `panel-dlg`（宽 920 px、体内标题隐藏、发送器内容与面板体一致）、遮罩 / Esc / 关闭逐层生效、功能坞页签 15 个且不含复杂面板、深链 `?panel=composer` 直达弹窗，控制台 0 报错。
> - **v3.139**：**原型 v3.24：面板内容增强（指标条 + 左清单右主体）**（原型：`docs/ui-prototype`；描述层：`docs/ui-spec/`；客户端代码不变）：① **通用内容件（新增 §26.3.2）**：`helpers.js` 增 `kpiRow(items)`（顶部指标卡行：值 + 标签 + 可选注）、`dpCols(side, main)`（弹窗面板双栏：左清单 + 右主体，≤720 px 叠单列）、`dpItem(on, act, value, title, sub)`（清单项按钮，选中态 `.on`），`components.css` 配套 `.kpi-row` / `.kpi` / `.dp-cols` / `.dp-item` / `.flow-head` / `.flow-list` / `.flow-msg` / `.code-head` / `.code-block` / `.edit-target` / `.edit-table` / `.chk-val` / `.tiny-table tr.off`。② **声明式面板补全**：`specPanel(def)` 支持 `kpis`（标题后插入指标条）；27 个 `PANEL_SPECS` 面板各补 2–4 个能从表格 / 数据算出的指标与 ≥1 个操作入口（`ACT_COPY` 复制面板文本 / `ACT_EXPORT(file)` 导出 / `ACT_OPEN(id, label)` 跳关联面板或打开固定对话框）；声明式面板内容顺序固定为「标题 → 指标条 → 说明 → 主内容 → 注记 → 操作」。③ **5 个弹窗面板改专用渲染**（从 `PANEL_SPECS` 移入 `PANEL_BODY`）：`follow` 追踪流（流列表 + 端点 / 4 指标 / 双向消息，未解出应用层时只标元数据、不伪造明文）、`codegen` 代码生成（来源请求列表 + curl / Python / JavaScript / Go 页签，片段不含 Cookie / Authorization）、`editpkt` 编辑封包（目标包 + TTL / Window / Payload 行内校验，任一失败禁用发送）、`replay` 批量重放（方案列表 + 进度条与启停）、`mockserver` Mock 服务器（端口 + 服务开关 + 规则增删启停）；新增 14 个动作处理器（`follow-pick` / `follow-copy` / `codegen-pick` / `codegen-lang` / `codegen-copy` / `replay-pick` / `replay-run` / `replay-stop` / `edit-send` / `edit-reset` / `mock-svc` / `mock-toggle` / `mock-add` / `mock-del`，其中 10 个为静态 `data-act` 进生成物，另 4 个经 `dpItem` / `seg` 动态绑定），演示数据 `REPLAY_SCHEMES` / `MOCK_RULES` / `MOCK_CFG` / `EDIT_CFG`（`FIELD_ROOTS` 增 `edit` / `mock` 字段根）与 `state.followFlow` / `codegenLang` / `codegenSeq` / `replaySel` / `replayRun`。④ **描述层与自检**：`tools/ui-spec.js` 新增动作域 `panels-content`（前缀 `follow` / `codegen` / `replay` / `edit` / `mock`）；新增原型自检 `tests/content.check.js`（60 条断言）；生成物 `225 动作 / 69 字段 / 63 面板 / 17 域`；`global.md` §7「面板内容件」、`screens.md` 各页防误判、`changelog.md` v3.24。⑤ **验证**：原型八个自检全绿（buttons / channels / toolbox / wechat / contrast / seq / surface / content 共 546 条 ok）；`node tools/ui-spec.js --check`（225 动作 / 69 字段 / 63 面板 / 6 页面 / 9 对话框）与 `node tools/doc-lint.js` 通过；无头 Chrome 冒烟 0 报错（`conv` 功能坞 4 指标 + 2 操作、`follow` 选流后消息条数随流变化、`codegen` 切 Python、`mockserver` 增删规则与启停、`editpkt` 越界标红并禁用发送、通过后追加发送包、`replay` 运行与停止）。
> - **v3.140**：**原型 v3.25：面板内容补全（全量面板指标条 + 取值器 / 解码器左清单右主体）**（原型：`docs/ui-prototype`；描述层：`docs/ui-spec/`；客户端代码不变）：① **全量指标条**：`panel-renderers.js` / `protocol-panels.js` 的专用渲染面板在标题下补 `kpiRow`——三通道 63 个面板（可见 71 项）全部有 2–4 个从当前数据算出的指标：详情（长度 / 方向 / 归属 / 状态）、封包（长度 / 方向 / 归属）、数据流量（包 / 总字节 / 峰值桶 / 平均包长）、规则面板共用（规则 / 启用 / 停用，拦截器加「待决」队列数）、发送器（方案包 / 循环 / 已发 / 失败）、HTTP 发送器（方法 / 目标 / 次数 / 间隔）、封包比对（未运行：左侧 / 右侧字节 + 待比对；运行后：差异 / 相同 / 行 / 显示）、工具箱（当前协议 / 协议族 / 协议工具 / 当前组）、日志（显示 / 总计 / 警告 / 错误）、网卡（网卡 / 在线 / 当前 / 快照）、协议分层（协议 / 包 / 字节 / 应用层）、端点（端点 / 远端 / 本机 / 总字节）、专家（条目 / 错误 / 警告 / 提示）、AI-MCP（服务 / 端口 / 协议）、本地 API（服务 / 端口 / 端点 / 仅回环）、WebHook（服务 / 接管域 / 回调）、转发器（服务 / 并发 / 队列 / 丢弃）、编辑封包（目标包 / 字段 / 校验通过 / 状态）。② **双栏扩到 7 个弹窗面板**：`values` 取值器（左清单 `value-pick`：6 个取值项；右主体 4 指标 + 来源卡 + 重新求值 `value-eval` / 删除 `value-del` / 复制）、`decoder` 解码器（左清单 `decoder-pick`：8 个解码器；右主体 4 指标 + 说明卡 + 测试区 `decTest.input` / `decoder-run`）；新增 `.dp-card`（来源 / 说明卡）与 `state.valueSel`。③ **修复**：`decoder-run` 的编解码方向取自按钮 `data-dir`（原先恒用 `DEC_TEST.dir`，导致「编码」按钮与解码等效）；`value-add` 新增后选中新项、`value-del` 删除选中项后回落清单第一项；弹窗内「复制 / 导出面板文本」优先取 `.panel-dlg-body`（原先回落到弹窗底下的功能坞）；深链 `?panel=<dock 面板>` 展开右侧功能坞。④ **描述层**：`tools/ui-spec.js` 动作抽取补扫 `dpItem(on, '<act>', …)` 的第二个参数（动作 225 → 229：`follow-pick` / `codegen-pick` / `replay-pick` / `decoder-pick` / `value-pick` 入表）；`global.md` §7「面板内容件」补「来源卡」「指标口径」两行与 v3.25 覆盖说明；`panels.md` / `actions.md` / `manifest.json` 重建。⑤ **验证**：`tests/content.check.js` 新增第 10–12 节（全量面板 2–4 指标卡、各专用面板指标文案、比对前后指标切换、取值器 / 解码器双栏的选择 / 求值 / 新增 / 删除 / 编解码方向）；8 个原型自检全绿，`node tools/ui-spec.js --check` 通过，`node tools/doc-lint.js` 通过；无头浏览器实机核对取值器 / 解码器双栏、详情 / 拦截器 / 工具箱 / HTTP 发送器 / 封包比对指标条。
> - **v3.141**：**原型 v3.26：面板易用性（双栏清单过滤 + 统一空状态 + 功能坞面板放大到弹窗 + 相关面板 + HTTP 实时校验）**（原型：`docs/ui-prototype`；描述层：`docs/ui-spec/`；客户端代码不变）：① **双栏清单过滤**：`helpers.js` 新增 `dpQueryOf(pid)` / `dpFilterHit(pid, text)` / `dpCountText(pid, shown, total)` / `dpFilter(pid, ph)`（`<input data-role="dp-filter" data-panel="<pid>" data-focus="dpq-<pid>">`），`state.dpQuery` 按面板 id 存过滤词；`events.js` 的 `input` / 组合输入事件实时写回并重渲染（焦点经 `data-focus` 保持），`Esc` 清空、`Enter` 不提交；5 个双栏面板左清单接入：`values`（名称 / 种类 / 类型 / 结果）、`decoder`（名称 / 类型 / 版本 / 描述）、`follow`（域名 / IP / 协议）、`codegen`（方法 / URL / 序号）、`replay`（方案名 / 循环方式，保留原下标作 `data-value`，补 `data-scroll="replaylist"`）；`.dp-count` 有过滤词时显示「匹配 / 总数」；`value-add` 清掉 `values` 过滤词保证新项可见。② **统一空状态**：`dpEmpty(icon, title, hint, action)` + `.dp-empty`（图标 + 标题 + 原因 + 可选主操作）；取值器（无取值项 → 添加表达式；过滤无命中 → 清除过滤 `panel-filter-clear`）、解码器 / 追踪流 / 代码生成 / 批量重放（过滤无命中）、追踪流（无包 → 开始抓包）、代码生成（无请求 → 去 Web 抓包）、拦截队列为空、发送器方案为空、端点统计无该类型、专家信息无该级别统一改用空状态。③ **放大到弹窗**：功能坞标题栏新增 `panel-expand`（`expand` 图标）——把当前轻量面板以模态弹窗打开（复用同一 `renderPanelBody`，`dockPanel` 指向复杂面板时回落 `detail`）；弹窗标识区分「功能坞面板 · 放大查看」/「复杂面板 · 弹窗」，关闭后回到原功能坞面板。④ **相关面板**：`panel-data.js` 新增 `PANEL_RELATED`（63 个面板各 2–3 个同通道或三通道共用候选），`workspace-chrome.js` 新增 `relatedPanels(id)` 并在 `renderPanelBody` 末尾追加 `.dp-related` 行（按通道可见性裁剪、去自身；桌面走 `panel` 分流，移动端只列 `mobile` 面板并走 `mobile-panel`）。⑤ **HTTP 实时校验**：`panelHttp` 复用 `parseHttpInputs` 渲染 `data-role="http-check"` 校验行（✓ 通过显示方法 / URL / 次数 / 间隔；⚠ 非法显示原因并禁用 `http-send`），与 `http-send` 共用同一套规则与文案。⑥ **键盘与样式**：双栏清单项焦点下 `↑` / `↓` 切换并选中（`render()` 重渲染后焦点跟随 `.dp-item.on`）；`.dp-filter` / `.dp-empty` / `.dp-related` / `.dp-rel` / `.send-status.ok`；长表格表头在 `.dock-body` / `.panel-dlg-body` 内 `position: sticky` 吸顶。⑦ **描述层与自检**：`tools/ui-spec.js` 在 `panels-content` 域登记 `panel-expand` / `panel-filter-clear`（动作 229 → 231）；`global.md` §7 补「过滤框」「空状态」「相关面板」「放大查看」四行；`tests/content.check.js` 新增第 13 节，`tests/surface.check.js` 的「页签不含复杂面板」断言收紧到页签行；8 个原型自检、`ui-spec.js --check`、`doc-lint.js` 通过；无头 Chrome 实机核对。
> - **v3.142**：**UI 设计全面审计（原型 v3.26 不变；仅修描述层与注释一致性）**（`docs/ui-prototype` / `docs/ui-spec` / 规范；客户端代码不变）：① **审计方法**：一次性脚本按原型加载顺序载入全部 31 个 JS（DOM 桩 + 禁定时器），对 268 个渲染面逐一执行并断言——桌面 3 平台 × 5 页面、窗口三态（最小化 / 最大化 / 关闭）、三通道全部可见面板 `renderPanelBody`、三通道全部功能坞 `renderDock(true)`、9 个固定对话框 + HTTP 响应窗 + 改键窗、三通道全部面板 `renderPanelDialog`（29 弹窗 + 34 放大）、移动 3 平台 × 5 页面、三通道全部 `mobile:true` 面板 Sheet、微信工作台 4 页签 + 未同意 / 模块禁用 / 存储弹窗 / 画像弹窗 + 移动端、命令面板（含无结果）、应用选择器、6 组工具菜单、字节查看器（桌面 / 移动）、右键菜单（桌面 / 移动）、规范侧栏。② **审计结果**：268 次渲染 0 异常；0 处 `undefined` / `NaN` / `[object Object]` / 「未实现」/「面板不存在」；24 类标签开闭平衡；每个可见面板均有标题 `.dp-title`、≥2 个指标卡、≥1 个可操作 `data-act`、底部「相关面板」行、无空 `tbody`；每个功能坞有 `dock-head` / `panel-expand` / `dock-body` / `dock-foot`；每个对话框有 `dlg-head` / `dlg-body` / `dlg-foot`；每个移动 Sheet 有可操作按钮。③ **审计发现并修正**：31 个原型 JS 文件头 banner 版本停在 v3.21–v3.24 → 统一 v3.26；`spec-panels.js` 注释「三通道共 60+ 个工具入口」→ 63；描述层 `docs/ui-spec/README.md` 的 `prototype_version: 3.24` → 3.26、动作计数 225 → 231（并写明 231 = `js/**` 225［字面量 220 + `dpItem` 生成 5］+ HTML 外壳 6）、`changelog.md` 范围与 `content.check.js` 说明、红线 9 补 v3.26 易用性条款；`screens.md` / `global.md` / `prototype-vs-src.md` front-matter 原型版本 → v3.26、`prototype-vs-src.md` 内容结构说明补 v3.25 / v3.26；规范内 3 处「原型 v3.24」基线 → v3.26。④ **审计不变量（新增面板 / 页面 / 对话框时须保持）**：新面板必须有 `.dp-title`、2–4 个 `kpi`、≥1 个 `data-act`、非空表格或空状态、相关面板行；新功能坞必须有放大按钮；新对话框必须三段结构；移动 Sheet 必须有主操作；新 `data-act` 必须进 `actions.md` 域且 `buttons.check.js` 有处理器；描述层版本与计数随原型同步。⑤ **验证**：8 个原型自检全绿（content 134 条 / surface 109 条）、`node tools/ui-spec.js --check`（231 动作 / 69 字段 / 63 面板 / 6 页面 / 9 对话框）、`node tools/doc-lint.js`、`dotnet build` 0 警告、`dotnet test` 全过。
> - **v3.97**：**F199 桌面多选网卡（目标条网卡 chips 可多选）**：`CaptureViewModel` 新增有序多选 `SelectedInterfaces` 与 `ToggleInterfaceSelection(iface)`——点击 chip 选中 / 取消，**至少保留一张**（只剩一张时点击不生效，避免空选择退回自动选卡）；`SelectedInterface` 保留为主选读写入口（赋值即重置为单张、`null` 清空）。目标条网卡 chips 选中态按 `SelectedInterfaces` 判定，右侧摘要多选时显示「A + B」（单选仍显示地址）；网卡页页脚同步显示「A + B」；`BuildStartRequest` 选中 >1 张时填 `Interfaces` 走多源归并，单张仍只传 `Interface`，应用模式不带网卡选择；`CaptureViewModelTests` +1（多选进请求、回退单张、最后一张不可取消、应用模式不带网卡），全量 **1176/1176**。
> - **v3.96**：**`MainViewModel.PacketRows` 切换批量集合（无界面元素变更）**：库页 / 工作台共用的包列表 DTO 集合改 `BatchObservableCollection<PacketRowDto>`，`LoadPacketsAsync` 由「清空 + 逐条 `Add`」改为 `ReplaceAll` + `Flush`，一整页（默认 `PacketPageSize` 条）只发一条 `Reset`，选中态与右键菜单逻辑不变；`AiAssistantViewModel` 在代码库中不存在（AI 侧为 `AiService` + `AnalysisInsightPanelViewModel`，无消息集合），原计划项结案；其余面板小集合（协议树、下拉选项等）保持 `ObservableCollection<T>`——它们一次性整体重建而非高频追加，批量窗口只会增加刷新延迟。
> - **v3.95**：**F299 扩展（其余高频视图集合切换）**：`CapturePage`（`_packetRows` / `_flowRows` / `_statRows` / `_processRows`）、`TxnWorkbenchPage`（`_reqRows` / `_groupRows` / `_statRows` / `_blockRows`）、`LogPanel`（`_rows`）由 `ObservableCollection<T>` 改为 `BatchObservableCollection<T>`——每轮刷新把 N 条追加合并为一条多元素 `Add`，批次末尾 `Flush()` 冲刷尾批；`MainViewModel.PacketRows` 与各面板小集合未切换（详见主文档 §7.1 落地现状）。同时代理侧 HTTPS 解密内 HTTP/1.1 请求接入 WebHook 决策闸（拒绝回 403，不新增界面元素）。
> - **v3.70**：**界面三处接线（无新增页面）**：① 发送方案管理区——`ComposerPanel` 非 HTTP 表单追加「发送方案（TCP / UDP）」区（方案名、`保存当前为方案` / `刷新方案`、方案行「填入」「删除」，`ComposerInput.TrySchemeFromInput` / `FillFields`，未注入 `ManageSenderSchemesUseCase` 时显示中文提示）；② 知识面板——新增 `KnowledgePanel`（`KnowledgePanelText` 格式化答案 / 特性 / 路径 / 缺口 / 来源标注），接入面板工作台 `knowledge` 面板（Analyze 组，面板工作台 **22 面板 / 7 组**，`WorkspacePanelCatalog.Features` / `Modules` 增 `knowledge`）；③ 插件设置页——新增 `PluginCenterViewModel`（11 权限开关、状态/形态标签、选中详情）+ `PluginCenterPage`（列表 / 详情 / 权限勾选 / 加载 / 卸载 / 重载 / 启停 / 应用权限），接入 `ShellPage.Plugins` 页面根、导航项「插件中心」与激活刷新；测试：`NetLens.Services.Tests` 新增 `WorkbenchFeatureTests`（8 项）、新建 `NetLens.Workbench.Tests`（`ModuleStubTests` 8 项）、`PanelWorkbenchViewModelTests` 改 22 面板断言、`NetLens.Cli.Tests` 期望表加 `knowledge`；Release 构建 0 错误（84 警告），全量测试通过，`doc-lint` 通过。**未做**：知识面板字段悬停独立宿主与面板内联引用跳转、LLM 在线润色在组合根注入 `IAiEngine`（默认离线回退）。细节见主文档 v3.70。

---

---

## 目录

| 文档 | 内容 | 版本 |
|---|---|---|
| 本文档 | §23 多平台 · §24 上下文菜单与字节查看 · §26 工作台 · §27 布局/会话/配置 · §28 双模式抓包 · §29 三通道隔离 · §30 MVVM 与界面服务 · §31 TKCode.Arc 接入 · §32 微信与小程序工作台 | v3.142（文件名保留 v3.8） |
| [docs/ui-spec](./ui-spec/README.md) | UI 描述层（客户端 UI 实现契约入口：页面 / 面板 / 动作 / 字段 / 原型 vs 客户端反误判；生成物由 `tools/ui-spec.js` 产出） | 原型 v3.26 基线 |
| 《[架构设计-v2-内核模块服务应用UI.md](./架构设计-v2-内核模块服务应用UI.md)》 | §0–§22、§30：内核/模块/服务/应用/装配/日志/依赖/合规/微信与小程序（§30） | v3.108 |
| 《[功能归属总表](./功能归属总表.md)》《[事件码总表](./事件码总表.md)》 | F01–F345 归属 / 事件码前缀与码段 | v3.103 / v3.95 |
| 《[微信与小程序抓包解包解码.md](./微信与小程序抓包解包解码.md)》 | 微信/小程序：事实基础 · 格式 · 解密画像 · 工作流 · 解码矩阵 · 安全 · 测试 · 来源 | v1.3 |
| 《[编程与架构规范.md](./编程与架构规范.md)》 | 编码 · 契约 · 日志 · 测试 · CI 门禁 · 文档关系 | v1.7 |
| 《[架构审计报告-v3.9.md](./架构审计报告-v3.9.md)》 | 审计发现 · 文档去重盘点 · 优化执行记录 | v6.38 |

- **平台与设计系统**：§23 多平台支持与跨端 UI 规范（形态 · 能力矩阵 · 抽象契约 · 设计令牌 · 分发与测试）
- **交互基础**：§24 上下文菜单与包二进制/文本查看（四类触发 · 命令目录 · Hex/文本双栏 · 查找与选区备注）
- **工作台**：§26 信息架构与 18 面板 · §27 布局/会话/配置中心 · §28 双模式抓包与协议自适应工具箱 · §29 三通道隔离与三张工作台分类视图（CH1–CH25）
- **实现层**：§30 UI 实现架构（MVVM · 13 个界面服务 · ArchTest · 失败码）· §31 TKCode.Arc 组件库接入（包清单 · 主题映射 · 控件映射 · 体积预算）
- **专项工作台**：§32 微信与小程序工作台（授权页 · 环境条 · 四页签 · 解码侧栏 · 状态与美化 · 验收）
- **契约与日志**：内核 / 模块 / 服务 / 应用层、日志与异常、许可证、依赖选型 → 《架构设计-v2-内核模块服务应用UI.md》§0–§22
- **文末**：§25 文档结束标记（§25 为历史编号，排在全文最后）

---

## 23. 多平台支持与跨端 UI 规范（`v2.8` 新增）

> 目标：同一套核心能力（抓包/解析/归属/顺序/规则/存储）覆盖 **Windows、Linux、macOS、Android、iOS、HarmonyOS** 六端；平台差异只体现在**能力声明、平台适配实现与 UI 外壳**，不扩散到服务/应用/模块业务逻辑。本章与 §21（应用定向抓包与顺序）、§22（MIT 与零商业许可）共同构成跨端约束。

### 23.1 目标平台与产品形态

| 平台 | 最低/目标版本 | 产品形态 | 核心运行时 | UI 技术栈 | 定位 |
|---|---|---|---|---|---|
| **Windows** | Win10 22H2+ / Win11（x64、arm64） | 桌面全功能 | .NET 10（JIT 默认；AOT 子集可选） | Avalonia 12 | 主力平台；特权采集/改包唯一完整实现 |
| **Linux** | Ubuntu 22.04+ / Debian 12+ / glibc 2.35+ | 桌面全功能（X11/XWayland）+ CLI/Agent | .NET 10 | Avalonia 12 | 主力平台（桌面 + 服务端无头） |
| **macOS** | macOS 13+（arm64/x64） | 桌面全功能（沙箱发行版受权限限制） | .NET 10 | Avalonia 12 | 应用平面与代理路径为主，原始帧能力受限 |
| **Android** | Android 10+（API 29+） | 移动伴侣（本机 VPN/TUN + 远程 CoreHost） | 精简核心（`net10.0-android`，无插件/脚本） | .NET MAUI + `NetLens.UiKit` | 设备侧采集与轻量查看，重分析回落 CoreHost |
| **iOS** | iOS 16+ | 移动伴侣（扩展薄透传 + 远程 CoreHost） | Swift 壳 + 远程协议（扩展内不跑 .NET） | SwiftUI + 共享设计令牌 | 仅隧道/代理与远程查看，不做本地解析 |
| **HarmonyOS（鸿蒙）** | HarmonyOS NEXT（API 12+，以 DevEco 目标 API 为准） | 移动伴侣（远程 CoreHost） | 设备侧无 .NET；ArkTS + `IRemoteCoreClient` 协议 | ArkTS / ArkUI 原生 | 远程查看与轻控制；设备侧隧道能力待真机核验 |
| Web 控制台（补充） | 现代浏览器（桌面/平板） | 浏览器只读/轻控制台（已有 `NetLens.WebConsole`） | 宿主为桌面/Agent | 静态资源 + 同远程协议 | 远程查看/演示/诊断，不承担高性能采集 |

> 说明：HarmonyOS 与 iOS 的 VPN/隧道能力依赖系统扩展机制与审核；具体权限名、API 等级与上架要求以 DevEco Studio/华为开发者文档、Apple 开发者文档及真机实测为准（§23.10 风险表）。**架构上不假设这些能力一定可用**：不可用时自动落到"远程伴侣 + 本机代理"形态。

**移动端接入形态（A–E，v3.14 自归档旧方案迁入）**

| 形态 | 原理 | 可抓范围 | HTTPS 解密 | 改包/断点 | 适用场景 |
|---|---|---|---|---|---|
| A 局域网/热点代理 | 手机 Wi-Fi 代理指向桌面 `ProxyServer`（默认 8888） | 遵守系统代理的 App | 是（手机安装桌面 CA） | 是（桌面代理） | 快速入门；浏览器与多数 App |
| B ADB 反向代理 | `adb reverse tcp:8888 tcp:8888` + 手机代理设为 `127.0.0.1:8888` | 同 A；USB 场景不暴露局域网端口 | 是 | 是（桌面代理） | 模拟器、USB 真机、免局域网配置 |
| C 手机 VPN + 隧道网关 | 手机 `VpnService` / `NEPacketTunnelProvider` 接管路由 → 加密隧道（`netlens-tunnel/1`）→ 桌面 M10 网关 → tun2socks → 桌面 MITM 代理 | 不遵守代理的 App；非 HTTP 的 TCP/UDP（旁路查看原始包） | 是（桌面 CA） | 是（经代理层；原始包改包仅捕获端支持时） | 抓 App、无视代理的流量、按 App 分流 |
| D 手机独立运行（Android 优先） | 设备侧精简核心（无插件/脚本）+ 本地代理 + TUN，离线可用；重分析回落 CoreHost | 同 C | 是（设备自签 CA） | 是（应用层） | 不便带电脑的现场测试 |
| E Web 远程控制台 | 桌面或 Agent 启动 `NetLens.WebConsole`，手机浏览器扫码进入 | 只查看/轻控制桌面已抓数据 | — | 只读或受控 | 手机实时看包、AI 问答、发过滤 |

> 说明：**C 为主力形态**（隧道协议与网关见主文档 §4.10；配对 / 证书门户 / ADB 见 §4.11；Web 控制台见 §7.4）；**B 仅用于 USB / 模拟器**；**D 仅 Android**（精简核心；iOS 扩展不加载 .NET）；iOS 在无 Network Extension entitlement 时回落到 A/B 或 E。

### 23.2 平台能力矩阵

图例：✔ 原生支持；◐ 有条件/受限（需组件、权限、root 或审核）；✘ 不支持；— 不适用。

| 能力 | Windows | Linux | macOS | Android | iOS | HarmonyOS |
|---|---|---|---|---|---|---|
| 实时原始抓包 | ✔ WinDivert NETWORK 层（用户自备，§22） | ✔ AF_PACKET（`CAP_NET_RAW`/root） | ◐ BPF（需权限；沙箱版受限） | ◐ `VpnService` TUN（IP 层，无原始帧）；root 可 AF_PACKET/eBPF | ◐ `NEPacketTunnelProvider`（需 entitlement） | ◐ 设备侧 `VpnExtensionAbility`（能力/权限待真机核验）；默认不做本地抓包 |
| 应用定向抓包（§21） | ✔ WinDivert FLOW/SOCKET + 5 元组归属 | ◐ eBPF 可选；否则 `/proc` + 用户态后置过滤 | ◐ libproc 后置归属；`pktap` 元数据可选核验 | ◐ VPN 允许列表 + `getConnectionOwnerUid`（API 29+） | ✘ 公开保证；仅本机代理/CA 或远程 | ◐ 设备侧 bundle 级（若可得）；主要靠 CoreHost 归属 |
| 包归属（5 元组→应用） | ✔ Exact/High（FLOW/SOCKET/OS 表/ETW） | ◐ High（`/proc/net` + inode）；eBPF 可达 Exact | ◐ High（libproc/sysctl） | ◐ High（UID→包名；短连接/UDP 可能 Unknown） | ✘（Unknown） | ◐ 设备上报 + CoreHost 归属 |
| 拦截/改包/注入 | ✔ WinDivert（NETWORK 层） | ◐ NFQUEUE（需 `CAP_NET_ADMIN`） | ◐ 受限（BPF 只读为主；代理/断点路径可用） | ◐ 代理/断点路径（本机 VPN 内改写受限） | ◐ 代理/断点路径 | ◐ 经 CoreHost 代发/代理路径 |
| 系统代理 | ✔ WinINet/WinHTTP | ◐ GNOME/KDE 环境变量/设置 | ✔ networksetup | ◐ 需用户手动/ADB 辅助；VPN 模式下走隧道 | ◐ 需手动配置/描述文件 | ◐ 系统 VPN/代理设置由用户确认；伴侣模式不改系统代理 |
| 证书安装/信任 | ✔ 用户/机器证书库 | ◐ 系统/NSS/浏览器信任库 | ✔ 钥匙串（需用户确认） | ◐ 用户证书 + 手动信任步骤 | ◐ 描述文件 + 设置中手动信任 | ◐ 证书安装/信任受系统限制，按真机核验 |
| TUN/VPN | ✔ Wintun（预编译签名 DLL） | ✔ `/dev/net/tun` | ◐ utun | ✔ `VpnService` | ✔ `NEPacketTunnelProvider` | ◐ `VpnExtensionAbility`（可选） |
| 后台持续采集 | ✔ 服务/托盘 | ✔ 服务/后台进程 | ◐ 需常驻/菜单栏应用 | ◐ 前台服务 + 常驻通知（受电池优化限制） | ◐ 受限（后台模式 + 系统挂起策略） | ◐ 受系统生命周期限制（§23.5） |
| 本地解析/会话库/规则/AI/插件 | ✔ | ✔ | ✔ | ◐ 精简子集（解析/会话/筛选；无插件与脚本） | ◐ 精简子集（查看/远程为主） | ✘ 本地引擎；全部在 CoreHost |
| 远程 CoreHost 客户端 | ✔（可选） | ✔（可选） | ✔（可选） | ✔ | ✔ | ✔（主要形态） |

### 23.3 跨平台分层与共享策略

**（1）总则 P1–P8**

| # | 原则 | 说明 |
|---|---|---|
| P1 | **核心共享、头部分离** | `Kernel`/`Modules.*`/`Services`/`Application`/`Algorithms` 为共享核心（`net10.0`）；各端只是宿主头（bootstrap + UI + 平台服务注册），不复制业务逻辑 |
| P2 | **平台差异只落在两处** | ① `Modules.Platform` 内的条件编译实现；② UI 外壳（`IPlatformUiProfile` 驱动的主题/导航）。服务/应用/其他模块不得出现平台分支（§10.8.1） |
| P3 | **能力声明而非假设** | 每端启动时由 `PlatformProbe`/`PlatformCapabilities` 声明可用能力；UI 据此显示/隐藏/降级，禁止"假定有 root/有 entitlement" |
| P4 | **重型能力留在宿主** | 解析、归属、AI、插件、规则编辑、导出等留在桌面/CoreHost；移动端只做采集/展示/轻筛选 |
| P5 | **协议优先于共享代码** | HarmonyOS/Web 等非 .NET 端通过 `IRemoteCoreClient` 协议复用核心，不要求 .NET 运行时移植 |
| P6 | **UI 令牌单一来源** | `design/tokens/platform-tokens.json` 生成各端主题；共享控件在 `NetLens.UiKit`，平台专属外观由令牌与少量样式覆盖实现 |
| P7 | **预算与降级随平台** | 移动端包体/内存预算更紧；默认只加载必选模块子集（§1.1、§16 内存调度） |
| P8 | **许可证与商店合规一致** | 仍为 MIT、零商业许可；移动端不打包 Npcap/WinDivert/tshark；第三方 SDK 须过许可证白名单与隐私清单（§22、§23.8） |

**（2）共享与平台差异边界**

| 层/工程 | 共享方式 | 平台差异处理 | 禁止 |
|---|---|---|---|
| `NetLens.Kernel` / `Modules.*` / `Services` / `Application` / `Algorithms` | 全平台共享同一源码与程序集（`net10.0`，Android/iOS 用对应 TFM 重新编译） | 仅通过契约 + `PlatformCapabilities` 感知差异 | 在业务代码写 `#if ANDROID`/`#if WINDOWS` 分支（平台条件编译只允许出现在 `Modules.Platform`、`Mobile.*` 宿主头、`Workers/Helpers` 宿主壳） |
| `NetLens.Modules.Platform` | 按 OS 条件编译 | Windows/Linux/macOS/Android/iOS 各自实现 `IAppCatalog`、`ISystemProxy`、`ICertificateStore`、`IPlatformEnvironment`、`IPlatformLifecycle`、`IPlatformUiProfile` 等 | 平台实现泄漏到服务层；在 Platform 内做业务编排 |
| `NetLens.App`（Avalonia） | Windows/Linux/macOS 共用 | 由 `IPlatformUiProfile` 切换 Fluent/Adwaita/macOS 令牌与窗口装饰；平台服务经 DI 注入 | 为每个桌面系统复制一份 UI 工程 |
| `NetLens.UiKit` | 桌面 + Android 共用（iOS 用 SwiftUI 对应实现，共用令牌） | 令牌 + 共享控件 + 自适应布局；平台专属控件仅做薄包装 | 在控件内直接调用平台 API 或业务服务 |
| `NetLens.Mobile.Android` | 复用共享核心 + `UiKit` | `VpnService` 前台服务、`ConnectivityManager` 归属、通知/权限引导 | 加载桌面全部模块；在 Activity 里做解析/存储 |
| `NetLens.Mobile.iOS` | SwiftUI 壳 + Swift 隧道扩展；令牌与 DTO 协议与桌面对齐 | `NEPacketTunnelProvider` 薄透传；无 .NET 于扩展 | 扩展内加载 .NET、做解析/归属、长期驻留内存 |
| `NetLens.Mobile.HarmonyOS` | **独立 ArkTS 工程**，复用协议 DTO（JSON schema 生成 ArkTS 类型） | `RemoteCoreSession`（`IRemoteCoreClient` 协议实现）、ArkUI 页面、可选 `VpnExtensionAbility` | 假设可运行 .NET/APK；在设备侧实现解析/归属引擎 |
| `CoreHost`（`NetLens.CoreHost` 模式 / `netlens-agent`） | 无界面核心宿主：复用 Kernel+必选模块+Services（+可选模块） | 监听本地回环或 TLS WebSocket；`HostProfile.CoreHost`；能力由 `CoreHello` 宣告 | 把 CoreHost 当作绕过权限/许可证的通道（仍受 §22 约束） |

**（3）远程 CoreHost 协议（`IRemoteCoreClient`，v2.8）**

| 项 | 约定 |
|---|---|
| 传输 | 控制面：TLS WebSocket（`wss://`，自签证书指纹固定）或本机回环；数据面：同一连接上的二进制批量帧（`PacketUploadBatch`，每批 ≤64 包或 ≤256 KB），不逐包 JSON |
| 握手 | 客户端发 `CoreHello` 提议 `ProtocolVersion`（SemVer Major.Minor）；宿主回 `CoreHello`（HostVersion/HostProfile/PlatformCapabilities/SessionId）；Major 必须相等，Minor 取交集；不兼容返回 `MOB-3003` 并断开 |
| 认证 | 首次配对：桌面显示二维码/6 位配对码 + 证书指纹；客户端确认后颁发长期设备令牌（存 OS 安全存储）；后续自动重连；令牌可撤销 |
| 命令 | `TinyJsonRpc` 风格：`invoke(command, argsJson) → resultJson`；只暴露应用层用例白名单（查询/筛选/会话/抓包控制/应用列表/诊断），**不暴露**任意模块方法或文件系统 |
| 事件 | `subscribe(topics, afterSequence)` → `CoreEvent(Sequence, Kind, PayloadJson)`；按 `Sequence` 单调递增，断线重连可从 `AfterSequence` 续订（与 §21 顺序不变量一致） |
| 上传/下行 | 移动设备上传的包保持源侧序号与 `OwnerPidHint`/`OwnerSourceHint`；宿主 `CaptureSequencer` 统一赋全局 `Sequence`（§21.6.4） |
| 限额 | 单连接订阅 ≤32 主题；事件队列有界（默认 4096，溢出丢弃最旧并记 `MOB-2004`）；请求超时默认 10s；心跳 5s；空闲 60s 断开 |
| 隐私 | 远程默认只传元数据/包摘要；载荷上传需用户在移动端显式开启；令牌与指纹不写入日志 |

**（4）HarmonyOS 伴侣数据流（默认形态）**

```mermaid
flowchart LR
    A[ArkTS UI 页面] --> B[RemoteCoreSession<br/>IRemoteCoreClient 实现]
    B -->|TLS WebSocket 控制面| C[CoreHost<br/>Desktop / netlens-agent]
    B -->|二进制批量帧| C
    C --> D[Capture / Attribution / Storage]
    E[HarmonyVpnAbility<br/>可选 VpnExtensionAbility] -->|设备流量隧道| C
    C -->|CoreEvent 按 Sequence| B
    B --> A
```

1. 用户在 HarmonyOS 客户端扫描桌面二维码完成配对（设备令牌 + 指纹固定）。
2. 客户端调用 `ConnectAsync` → `CoreHello` 协商能力；若 `PlatformCapabilities.RawCapture=false`，UI 隐藏"本机抓包"，显示"远程会话"。
3. 远程会话列表/包列表/应用列表/诊断均来自 CoreHost 的 DTO 与事件流；客户端只做渲染、筛选与分页请求（带 `AfterSequence`）。
4. 若设备侧 VPN 扩展可用，`HarmonyVpnAbility` 将设备流量经隧道转发到 CoreHost 的 `TunnelGateway`（复用 M10）；设备侧不做解析，只上传原始包/事件并附源侧序号。
5. 断线自动重连（指数退避 1s→30s），重连后按 `AfterSequence` 续订；会话状态与抓包状态以 CoreHost 为准。

### 23.4 平台抽象契约与实现清单

| 契约（Kernel） | 用途 | Windows | Linux | macOS | Android | iOS | HarmonyOS（ArkTS 侧） |
|---|---|---|---|---|---|---|---|
| `IPlatformEnvironment` | OS/版本/架构/设备形态/能力位 | `WindowsEnvironment` | `LinuxEnvironment` | `MacOsEnvironment` | `AndroidEnvironment` | `IosEnvironment` | `RemoteEnvironment`（由 `CoreHello` 填充，只读） |
| `IPlatformLifecycle` | 前台/后台/挂起与后台采集许可 | `DesktopLifecycle`（恒前台） | `DesktopLifecycle` | `MacLifecycle`（菜单栏/常驻） | `AndroidLifecycle`（前台服务/电池优化引导） | `IosLifecycle`（后台模式/挂起） | `HarmonyLifecycle`（页面/后台任务约束） |
| `IPlatformUiProfile` | 主题/密度/圆角/导航/安全区/动效 | Fluent（Compact） | Adwaita（Standard） | macOS（Standard） | Material 3（Comfortable） | iOS（Comfortable） | HarmonyOS Design（Comfortable） |
| `IRemoteCoreClient` | 远程核心连接/命令/事件 | 可选实现 | 可选实现 | 可选实现 | `AndroidRemoteCoreClient` | `IosRemoteCoreClient` | `RemoteCoreSession`（ArkTS） |
| `IAppCatalog`（§4.14） | 应用目录/进程实例 | `AppCatalog`（Toolhelp/包族名） | `/proc` 实现 | libproc 实现 | `AndroidAppCatalog`（PackageManager） | 仅已安装/远程应用（受限） | 经 CoreHost 的远程应用列表 |
| `ISystemProxy` / `ICertificateStore` | 系统代理/证书 | WinINet/WinHTTP + 证书库 | gsettings/NSS/系统 CA | networksetup/钥匙串 | 引导手动/ADB；用户证书 | 描述文件 + 手动信任 | 以系统能力为准，不可用则隐藏入口 |
| `IPrivilegeService` / `ITunDevice` | 提权/TUN | UAC + Wintun | pkexec/setcap + `/dev/net/tun` | 管理员授权 + utun | `VpnService` 授权 | Network Extension | `VpnExtensionAbility`（可选） |

> 实现约束：`Modules.Platform` 内部按 TFM 条件编译（`net10.0`、`net10.0-android`、`net10.0-ios`），对外只暴露契约；新增平台时只新增平台实现与 `HostProfile` 宿主头，不改服务/应用层。

### 23.5 移动端生命周期与后台采集

| 状态 | 含义 | 采集行为 | UI 呈现 | 事件 |
|---|---|---|---|---|
| `Foreground` | 应用可见且前台 | 正常采集/远程连接 | 顶部"抓包中"状态与实时速率 | `MOB-1001/1002` |
| `Background` | 退到后台但有后台许可 | Android：前台服务继续；iOS：按系统授予的后台时间继续，超时暂停；HarmonyOS：按系统后台任务策略 | 通知栏常驻（Android）；返回前台恢复 | `MOB-1002` |
| `Suspended` | 被系统挂起/无后台许可 | 暂停采集，保留会话与序号；远程连接保活尽力而为 | 返回前台时明确提示"已暂停，是否继续" | `MOB-2003` |
| `Terminated` | 进程被回收/用户强杀 | 会话已持久化部分保留；CoreHost 侧会话不受影响 | 下次启动恢复最近会话 | `MOB-1003` |

| 平台 | 关键机制 | 约束与降级 |
|---|---|---|
| Android | `VpnService` + 前台服务（常驻通知）；`ConnectivityManager` 网络回调；`onRevoke` 处理用户/系统撤销；`getConnectionOwnerUid`（API 29+）；`AddAllowedApplication` 应用定向；Doze/电池优化白名单引导 | 用户撤销 VPN → 停止采集并提示（`MOB-2002`）；Android 14+ 前台服务类型与权限需声明；无 root 不可抓非 VPN 流量/原始帧 |
| iOS | App 与 `NEPacketTunnelProvider` 扩展；`NEVPNManager` 安装配置；后台模式仅限系统允许的类型；扩展内存严格受限 | 无 entitlement → 仅本机代理/远程查看；后台被挂起 → 明确暂停；扩展内不做解析 |
| HarmonyOS | ArkTS Stage 模型；页面生命周期与后台任务约束；可选 `VpnExtensionAbility`；分布式数据对象可用于多设备状态同步（可选） | VPN 扩展权限/上架要求待核验；不可用 → 伴侣模式（仅远程会话/诊断）；后台受限 → 显示暂停 |
| 通用 | 网络切换（Wi-Fi↔蜂窝）触发重连；断线指数退避 1s→30s；上传队列有界；电量/流量保护（移动网络默认不上传载荷） | 降级顺序：仅元数据 → 仅远程查看 → 只读离线会话 |

### 23.6 跨平台 UI 设计系统

**（1）设计令牌（`design/tokens/platform-tokens.json`，单一来源）**

| 令牌类别 | Windows（Fluent） | Linux（Adwaita） | macOS | Android（Material 3） | iOS | HarmonyOS |
|---|---|---|---|---|---|---|
| 主色 Accent | `#0067C0` | `#1C71D8` | `#0071E3` | `#6750A4`（动态取色可选） | `#0062CC` | `#0A59F7` |
| 背景 Surface | `#F3F3F3` / 暗 `#202020` | `#F6F5F4` / 暗 `#242424` | `#ECECEC`（半透明材质）/ 暗 `#1E1E1E` | `#FEF7FF` / 暗 `#141218` | `#F2F2F7` / 暗 `#000000` | `#F1F3F5` / 暗 `#000000` |
| 圆角 CornerRadius | 8 dp（控件 4） | 6–12 dp | 6–10 dp | 16 dp（卡片）/ 28 dp（胶囊） | 10–14 dp | 16 dp（卡片）/ 胶囊按钮 |
| 字体 Typography | Segoe UI Variable | Cantarell / Noto Sans | SF Pro / 苹方 | Roboto / 系统中文 | SF Pro / 苹方 | HarmonyOS Sans |
| 密度 Density | Compact（行高 28–32） | Standard（行高 32–36） | Standard（行高 28–32） | Comfortable（行高 ≥48） | Comfortable（行高 ≥44） | Comfortable（行高 ≥48） |
| 最小触控目标 | 32 dp（指针） | 32 dp（指针） | 32 dp（指针） | 48 dp | 44 pt | 48 vp |
| 导航 Navigation | 左侧 `NavigationView` + 顶部命令栏 | 左侧 Sidebar + HeaderBar | 左侧半透明 Sidebar + 统一工具栏 | 底部 `NavigationBar` + TopAppBar | 底部 `TabView` + 大标题 | 底部 `Tabs` + 顶部标题栏 |
| 窗口/标题栏 | 右上角最小化/最大化/关闭；Mica 可选 | 客户端装饰/HeaderBar | 左上角红黄绿交通灯 | 无窗口（全屏 + 安全区） | 无窗口（安全区 + Home 指示条） | 无窗口（卡片布局 + 安全区） |
| 动效 Motion | 短 150–250ms，缓出 | 200ms 标准 | 200–300ms 弹簧 | 300ms 强调曲线 | 300ms 弹簧/淡入 | 250ms 曲线 |

> 所有颜色/圆角/字号/间距以 JSON 令牌为唯一来源；原型文件中的 CSS 变量仅用于展示，落地时由生成器产出 Avalonia `ResourceDictionary`、SwiftUI `Color/Font` 扩展、ArkTS `$r('app.color.*')` 资源。v2.9 增补协议分区色令牌 `regionLink/regionNetwork/regionTransport/regionTls/regionApp/regionPadding`（`regionSemantic`，亮/暗各一套并写入六端 `tokens.light/dark`），仅用于字节查看器分区色带（§24.2）。
>
> 令牌 **v3.0**（`v3.16`）按 WCAG AA 校正对比度，上表主色为**亮色主题**取值：亮色下把主色压深到与白字 ≥ 4.5 : 1（Linux `#1C71D8`、macOS `#0071E3`、iOS `#0062CC`，macOS 强调文字 `#0058C4`、iOS `#0052AD`），次要文字同步压深（Linux `#656E78`、macOS `#636368`、iOS `#6B6B70`）；**暗色主题**保留各端高亮主色（Linux `#3584E4`、macOS / iOS `#0A84FF`、HarmonyOS `#3D7DFF`），主色上的文字改用深色 `accentFg`（`#08182E` / `#06182E` / `#00173D`，与 Windows 暗色 `#4CC2FF` + `#00263D`、Android 暗色 `#D0BCFF` + `#381E72` 同一手法）。原型外壳的平台色点仍用各端品牌主色；`tests/contrast.check.js` 守住六端 × 亮暗 6 组比值与 7 档强调色预设全部 ≥ 4.5 : 1。

**（2）响应式断点与布局**

| 断点 | 宽度（dp） | 典型设备 | 布局 | 包列表 | 详情 |
|---|---|---|---|---|---|
| Compact | < 600 | 手机竖屏 | 单列 + 底部标签（4–5 项） | 卡片式两行（首行：序号/应用/协议；次行：源→目的/长度/归属徽标） | 底部抽屉/全屏页 |
| Medium | 600–960 | 折叠屏展开/平板竖屏/小窗口 | 左侧导航栏（仅图标）+ 主区；可选分栏 | 列表 + 右侧详情抽屉（覆盖 40%） | 侧抽屉 |
| Expanded | > 960 | 桌面/平板横屏/鸿蒙 PC | 侧栏 + 主区 + 右侧/底部详情面板；命令栏/工具栏 | 多列表格（虚拟化） | 右侧固定面板或底部可调面板 |

**（3）页面与平台形态映射**

| 页面/功能 | 桌面（Win/Linux/macOS） | Android | iOS | HarmonyOS |
|---|---|---|---|---|
| 抓包工作台 | 侧栏 + 目标应用条 + 包表格 + 详情面板 + 状态栏 | 顶部抓包状态卡 + 应用筛选 Chips + 包卡片列表 + FAB 开始/停止 | 大标题 + 分段控件 + 分组列表 + 底部 Tab | 顶部状态卡 + 胶囊按钮 + 卡片列表 + 底部 Tabs |
| 应用选择器 | 模态对话框/侧边弹层（搜索 + 多选 + 实例展开 + 图标） | 全屏 Bottom Sheet（搜索 + 复选 + 应用信息） | 搜索式列表 + 复选 + 分组 | 半模态/全屏页 + 搜索 + 复选 |
| 目标条（已选应用） | 顶部横向 Chips（可移除、含归属统计） | 横向滚动 Chips（固定在列表上方） | 横向滚动 Chips | 横向滚动 Chips |
| 归属诊断 | 侧栏"诊断"页：组件状态/未归属率/迟到/缺口表格 | "诊断"Tab：卡片指标 + 明细列表 | "诊断"Tab：分组列表 + 指标卡 | "诊断"Tab：指标卡 + 列表 |
| 会话列表 | 左侧会话树/列表 + 归档操作 | 会话列表页（本地 + 远程） | 会话列表页 | 会话列表页 |
| 设置 | 侧栏设置页（分类 + 表单） | 设置页（分组列表） | 设置页（分组列表） | 设置页（分组卡片） |

**（4）输入方式与无障碍**

| 项 | 桌面 | 移动端 |
|---|---|---|
| 主输入 | 鼠标/键盘；快捷键（开始/停止 `F8`、搜索 `Ctrl/Cmd+K`、清除 `Ctrl/Cmd+L`、切换详情 `Enter`） | 触控；手势返回；长按菜单 |
| 悬停信息 | Tooltip/状态栏提示 | 不依赖悬停；点击展开/信息按钮 |
| 无障碍 | 键盘全可达、焦点环、屏幕阅读器名称 | 读屏标签、最小触控 44–48、对比度 ≥4.5:1、尊重"减少动态效果" |
| 本地化 | 文案外置（zh-Hans/en），数字/时间按区域格式化；不内嵌 CJK 字体（§1.2 S9） | 同左；移动端安全区与字号缩放适配 |

### 23.7 UI 参考原型（`docs/ui-prototype/netlens-ui-platforms.html`）

| 项 | 说明 |
|---|---|
| 目的 | 在写正式 UI 代码前，用可交互的 HTML 原型固定**六端外观、导航、布局与信息密度**，作为后期 Avalonia/SwiftUI/ArkTS 开发的参考依据与评审基线 |
| 覆盖平台 | Windows（Fluent）、Linux（Adwaita）、macOS、Android（Material 3）、iOS、HarmonyOS（HarmonyOS Design） |
| 覆盖页面 | ① 抓包工作台（目标应用条 + 包列表/卡片 + 归属徽标 + 详情）② 应用选择器（多选/实例/搜索）③ 归属诊断（组件/未归属率/迟到/缺口/Flow 表摘要）；**v2.9** ④ 包右键/长按上下文菜单（六端呈现）⑤ 包二进制与文本查看器（Hex + 文本双栏，叠加层）；**v2.9.1** 查看器补齐行号列 + 字节序号标尺表头、查找条、选区备注 chips/编辑条 |
| 交互 | 顶部切换平台；切换页面；点击包行/卡片查看详情（移动端为底部抽屉）；亮/暗主题切换；右侧"设计规范"面板显示当前平台令牌与布局说明；**v2.9** 桌面包行/包卡片右键（`contextmenu`）或键盘 `Shift+F10`/`ContextMenu` 键弹出平台样式上下文菜单，移动端长按 500 ms 弹出底部动作表式菜单；菜单首项与详情面板按钮打开二进制与文本查看器（可切来源、每行字节、大小写、编码、分区色带；点击字节/字符双向选中，右键选区弹选区菜单）；**v2.9.1** 查看器内 `Ctrl/⌘+F` 打开查找条（自动/Hex/文本、`n/m` 计数、`Enter/Shift+Enter`、`F3/Shift+F3`、`Esc` 逐层关闭），选区右键“为选区添加备注”或底部“添加选区备注”打开备注编辑条（Enter 保存 / Esc 取消），备注 chips 点击定位；状态条显示选区对应文本「…」；支持 URL 直达 `?view=bin`（打开查看器）、`?menu=1`（打开菜单）以及 `&find=45%2000&note=说明`（查找并选中首处 / 为选区添加备注） |
| 数据 | 内置演示数据（Chrome/微信/钉钉/终端/系统更新等应用，含 Exact/High/Inferred/Unknown 归属与迟到包示例），与 §21 模型一致 |
| 约束 | 单文件、零外部依赖（无 CDN/字体/图片请求）、离线可用；**不进入发布产物**，不引用生产代码；令牌落地以 `design/tokens/platform-tokens.json` 为准 |
| 使用 | 直接用浏览器打开；评审时按平台逐屏核对布局、触控目标、对比度与文案层级；开发时对照实现 `NetLens.UiKit` 与各端主题。支持 URL 直达（发评审链接用）：`?platform=windows/linux/macos/android/ios/harmonyos&page=workspace/apps/diag&theme=light/dark`，以及 `&view=bin`（打开二进制/文本查看器）、`&menu=1`（打开包上下文菜单）、`&find=…`（打开查找并选中首处）、`&note=…`（为选区/首处命中添加备注）；原型内联令牌与 `design/tokens/platform-tokens.json` 对齐，后者为唯一来源（含 `region*` 分区色令牌） |

### 23.8 打包、签名与分发矩阵

| 平台 | 产物 | 签名/公证 | 分发渠道 | 更新方式 | 注意事项 |
|---|---|---|---|---|---|
| Windows | MSIX（推荐）/ zip 便携版；`netlens-agent` 可选 | Authenticode 代码签名；驱动/组件按 §22 | 官网/GitHub Releases（§19） | 内置更新（覆盖/局部/热插拔，§19） | 不打包 Npcap/WinDivert；安装器引导用户获取组件 |
| Linux | tar.gz、AppImage、deb/rpm（可选 Flatpak） | 包签名/GPG（仓库）；AppImage 可选签名 | 官网/GitHub Releases/发行版仓库 | 内置更新 + 包管理器 | Flatpak/Snap 沙箱限制抓包，需说明或提供 helper 权限方案 |
| macOS | dmg/pkg（直装，推荐）；App Store 版另评估 | Developer ID 签名 + 公证（notarization）；App Store 版需沙箱 | 官网/GitHub Releases；Mac App Store（受限版） | 内置更新（dmg 替换，§19） | 沙箱版 BPF 受限；辅助功能/网络权限说明 |
| Android | AAB（商店）/ APK（侧载） | 上传密钥/Play App Signing；侧载 APK 签名 | Google Play/国内应用商店/官网 APK | 应用商店更新（桌面更新模块不用于移动端） | VPN 应用政策：必须使用 `VpnService`、披露数据安全、不得用于广告劫持；权限最小化 |
| iOS | IPA（App Store/TestFlight） | Apple 签名 + 描述文件；Network Extension entitlement 申请 | App Store/TestFlight | App Store 更新 | 扩展内存受限；无 entitlement 仅代理/远程模式；审核需说明用途 |
| HarmonyOS | HAP/APP（AppGallery Connect） | 华为签名证书 + Profile；AGC 上架审核 | 华为应用市场/企业内部分发 | 应用市场更新 | ArkTS 原生；权限（网络/VPN 扩展）按 AGC 与系统要求声明；不承诺与 Android 互通 |

### 23.9 测试矩阵与 CI

| 平台 | 构建/单测 | UI 冒烟 | 抓包/归属实测 | 运行环境 | 发布门禁 |
|---|---|---|---|---|---|
| Windows | `dotnet test`（net10.0）+ Platform 条件编译测试 | Avalonia Headless/截图对比 | 本机 WinDivert（用户自备组件）/Npcap 可选；归属准确率与顺序用例 | Win10 22H2/Win11 x64 | 体积、许可证、签名、`STAB-17/18/19` |
| Linux | 同上（`net10.0`） | Headless + Xvfb 截图 | AF_PACKET + `/proc`（容器内需 `CAP_NET_RAW`）；eBPF 可选 | Ubuntu 22.04/24.04、Fedora | 同上；无 WinDivert 依赖断言 |
| macOS | 同上 | Headless/截图 | BPF + libproc（需权限）；沙箱版验证降级 | macOS 13+（arm64/x64） | 公证、entitlement 说明 |
| Android | `net10.0-android` 构建 + 单测 | 模拟器/真机截图；UiAutomator 冒烟 | `VpnService` 授权、`getConnectionOwnerUid` 归属、后台切换、撤销 VPN | Android 10–15 模拟器/真机 | AAB、隐私清单、权限最小化 |
| iOS | Xcode 构建 + Swift 扩展单测 | 模拟器截图 | 远程/代理模式；隧道扩展（有 entitlement 环境） | iOS 16+ 模拟器/真机 | entitlement 说明、无 .NET 扩展断言 |
| HarmonyOS | DevEco 构建（HAP）+ ArkTS 单测 | 模拟器/真机预览 | 伴侣模式（连接 CoreHost 的会话/事件/断线重连）；VPN 扩展按能力核验 | DevEco 模拟器/真机（API 12+） | 上架清单、无本地解析引擎断言 |

> 跨端公共门禁：`eng/verify-licenses.ps1`（§22.5）、体积门禁（§1.1）、ArchTest（禁止业务层平台分支、禁止 UI 直接调用平台 API、禁止 HarmonyOS 工程引入 .NET/Android 依赖）、UI 令牌一致性（`design/tokens` 与各端资源 diff 为空）。

### 23.10 风险与待验证项

| 风险/待验证 | 影响 | 应对 |
|---|---|---|
| HarmonyOS `VpnExtensionAbility` 的第三方权限、可获取的包信息粒度与上架审核要求 | 设备侧隧道可能不可用或功能受限 | 默认伴侣模式不依赖它；Phase 3 在真机/DevEco 验证后再启用；不可用则隐藏入口并说明 |
| iOS Network Extension entitlement 审批与扩展内存上限 | 无 entitlement 无法做本机隧道 | 首版以远程 CoreHost + 本机代理为主；扩展保持薄透传；审核材料提前准备 |
| Android 14+ 前台服务类型/电池优化与厂商后台策略 | 后台采集可能被系统暂停 | `IPlatformLifecycle` 明示状态；引导电池优化白名单；暂停可恢复 |
| macOS App Store 沙箱限制 BPF | 商店版无法完整抓包 | 主推 Developer ID 直装公证版；商店版功能裁剪并在商店页说明 |
| Linux Wayland 原生支持与 Flatpak 沙箱 | UI 兼容/抓包权限问题 | 优先 X11/XWayland；提供 deb/rpm/AppImage；Flatpak 需 portal/helper 方案验证 |
| 跨端令牌漂移（原型/CSS/各端资源不一致） | UI 风格不统一、返工 | 令牌 JSON 单一来源 + CI diff 门禁；原型仅作参考，不直接复制 CSS 到生产 |

### 23.11 阶段计划与验收清单

| 阶段 | 内容 | 验收 |
|---|---|---|
| P0 | 契约与模型：`IPlatformEnvironment`/`IPlatformLifecycle`/`IPlatformUiProfile`/`IRemoteCoreClient` 及 DTO；`design/tokens/platform-tokens.json`；原型评审通过 | 契约单测；原型六端三屏可切换；令牌 JSON 通过 schema 校验 |
| P1 | 桌面三端：`NetLens.App` 接入 `IPlatformUiProfile`（Fluent/Adwaita/macOS 主题）；`NetLens.UiKit` 抽取包列表/目标条/归属徽标；Linux/macOS 抓包与归属冒烟 | Win/Linux/macOS 启动与主流程通过；体积不超 §1.1；无业务层平台分支（ArchTest） |
| P2 | Android：`VpnService` 前台服务、应用选择、UID 归属、生命周期降级；移动端精简 UI 复用 `UiKit` | Android 10–15 真机/模拟器通过；后台/撤销 VPN 提示正确；AAB 合规清单 |
| P3 | 远程 CoreHost + HarmonyOS 客户端 + iOS 远程/代理模式；`CoreHostServer` 与 `IRemoteCoreClient` 协议、配对、事件续订；HarmonyOS `VpnExtensionAbility` 按真机验证结果决定启用 | HarmonyOS 真机连接 CoreHost 查看实时会话/诊断；断线重连按 `AfterSequence` 续订；iOS 远程模式可用 |

**v2.8 验收清单**

1. 六端产品形态、能力矩阵与降级路径在 UI/文档中一致，不出现"某端能力被假设存在"。
2. 服务/应用/业务模块无平台条件编译分支（`Modules.Platform`、移动端宿主头、Workers/Helpers 壳除外）。
3. `design/tokens/platform-tokens.json` 为唯一令牌源，各端主题由其生成且 CI diff 为空。
4. 桌面三端共用一套 `NetLens.App` + `NetLens.UiKit`，仅主题/窗口装饰/平台服务不同。
5. Android 仅加载必选子集 + Tunnel 客户端，包体 ≤40 MB；无 root 不宣称原始抓包。
6. iOS 隧道扩展不加载 .NET、不做解析；无 entitlement 时自动落到远程/代理模式。
7. HarmonyOS 为独立 ArkTS 工程，不引入 .NET/Android 依赖；默认伴侣模式经 `IRemoteCoreClient` 协议工作。
8. 远程协议握手版本协商、配对认证、事件 `AfterSequence` 续订、有界队列与超时均有测试。
9. 原型 `docs/ui-prototype/netlens-ui-platforms.html` 覆盖六端 × 三屏且零外部依赖，作为 UI 评审基线。
10. 各端打包/签名/分发与商店合规清单齐全；许可证仍满足 §22（MIT、零商业许可）。

---

## 24. 上下文菜单与包二进制/文本查看（`v2.9` 新增）

> 目标：① 把**右击菜单**做成跨六端统一的交互能力（桌面右键、触屏长按、键盘菜单键、`⋯` 溢出按钮四种触发都落到同一 `ContextMenuModel`，命令统一路由到既有应用用例）；② 为每个包提供**二进制（Hex）与文本对照查看**，两者共享同一字节坐标、支持协议分区与双向选区联动，并能衔接知识助手与改包草案（只出草案）；③ **v2.9.1** 在字节查看器中补齐**行号列 + 字节序号标尺表头**、**查找**（自动/Hex/文本、计数、循环导航）与**选区备注**（Hex/文本共用 `ByteRange` 锚点、可定位），并强化 Hex 选区 ↔ 文本联动（状态条文本预览、命中/备注双列同步）。
> 涉及层：内核 `§3.9` 模型/契约 → 服务 `ContextMenuService` / `PacketBinaryViewService`（§5）→ 应用 `ShowContextMenuUseCase` / `InvokeContextMenuCommandUseCase` / `InspectPacketBytesUseCase`（§6.1）→ UI `ContextMenuController` / `BinaryViewerViewModel` + `HexTextView`（§7.1）；功能编号 F221–F244（§10.9）；事件码 `CTX-*` / `BIN-*`（§24.4、§11.7）。令牌与原型见 §23.6/§23.7。
>
> **落地现状（`v3.19`，桌面最小闭环）**：包列表行右键已可用——`Ui.TableList` 增可选 `contextMenu` 工厂（`Func<T, IReadOnlyList<(Text, Invoke)>>`），右键命中的行自动选中，菜单项在打开时按该行生成，定位 / 点外关闭 / 键盘导航交给平台原生 `ContextMenu`（不重复造浮层）。会话管理包行提供 复制包号 · 复制五元组 · 查看详情 · 在追踪流中查看，应用 / Web 工作台请求行提供 复制 URL · 复制包号 · 查看详情 · 在追踪流中查看。**未做**：Kernel `NetLens.Kernel.Menus` 模型与 `IContextMenuProvider` 插件贡献、`ContextMenuService` 去重排序与能力门控、`⋯` 溢出入口、长按 / 菜单键档案、字节查看器的多来源 / 查找 / 备注（见 §24.2「落地现状」）；届时把行内工厂替换为 `ContextMenuModel` 渲染器即可，调用点不变。`IOverlayService` 仍留作抽屉 / 自定义浮层宿主（菜单这类"贴指针弹出"交给原生控件更少代码）。
>
> **详情查看形态（`v3.120`）**：`packet.open.detail`（查看详情）与 `packet.binary.open`（查看二进制与文本…）在**网卡通道页与会话管理页**都落到**独立窗口** `PacketDetailWindow`（内部即 §24.2 的协议树 + 字节视图），这两页不再内嵌详情坞；关闭窗口 = 隐藏（选中包与视图状态保留），主窗口关闭时才销毁。应用 / Web 工作台的详情坞与面板工作台的 `detail` / `packet` 仍为内嵌面板。启动时按 `ui-detail.txt` 记忆自动恢复上次打开的那个包详情（见 §29.12 第 16 条）。
>
> **原型 1:1 复刻（`v3.127`，右键菜单 + 二进制与文本查看器）**：① **右键菜单**：`ContextMenuView` 由原生 `ContextMenu` 改为自绘 `Popup`（`.ctx-menu.win`：min 252 / max 330、圆角 8、内边距 4、项高 30、16px 图标槽、12px 文案、右对齐等宽快捷键、禁用项 `opacity .55` + 右侧 118px 原因、危险项红字、分组分隔线与插件分组标题「插件 · acme.tls-tools（Plugin 分区）」），纯函数 `BuildRows` 把模型项按原型顺序重排为 **包行 22 项 / 载荷选区 10 项**；键盘 ↑/↓ 跳禁用项、Enter 执行、Esc 取消；菜单最大高度按屏幕工作区动态约束并滚动（原型 `max-height: calc(100% - top - 8px)`）。模型项**不再按页面能力裁剪**：本页没有落点的命令保留原位置并置灰写明原因（`PacketContextMenu.WithPageCapability` / `PageUnavailableReason`），页面新增 `LoadCurl`（`HttpCurlBuilder` 从原始帧定位 HTTP/1.x 请求行生成 `curl -X … -H … --data-raw …`）、`ToggleBookmark`、`FilterApp` 能力；新增插件 provider `TlsToolsContextMenuProvider`（`acme.tls-tools`，优先级 100 走 Plugin 分区，非 TLS 会话禁用原因「非 TLS 会话」）；`packet.filter.proto` / `packet.filter.app` 文案带协议显示名与应用名，`packet.copy.curl` 禁用原因统一为「仅解码成功的 HTTP 请求可用」；会话管理页补「按协议筛选」接线。② **二进制与文本查看器**：`PacketDetailWindow` 尺寸改为原型模态 `780×566`（客户区）；`DetailDock` 字节视图按 `.binv` 分带重构——头部带（26px 主色浅底 cube 图标 + 两行标题「包 #N · 协议 · 长度」/「应用 · src → dst · 来源：X · 总长 N B」+ 协议树 / 字节页签）、浅底工具带（来源下拉 5 项含不可用原因、每行 8/16/32 共用描边分段控件、Hex 大小写、**格式化 · 2 位+空格**（宽松 / 紧凑，`HexDumpFormatter` 新增 `Spaced` 与紧凑列宽/标尺/映射）、偏移十六进制 / 十进制、编码下拉、分区色带、明文显示、查找、上 / 下窗、复制 Hex、复制文本、保存 .bin）、查找带（输入 + 自动 / Hex / 文本分段 + 计数 / 错误 + ↑ ↓ ×）、两行表头 + 数据行（`HexTextView` 字号 11.5 / 行高 ≥20、左右 14px 内边距、表头浅底与分隔线）、底部带（备注 chips / 编辑条 → 选区信息 + 添加选区备注 + 来源 / 总长说明 → 带 9px 色块的图例）；单击字节即按字节选中（`HexTextView` 单点选区由零宽改为整字节，拖选闭区间），档位重排后选区按原字节区间恢复；字节区右键为原型载荷选区菜单（10 项，未接入项置灰带原因，`查找下一处相同字节` 直接按选区 Hex 定位下一处）。③ **验证**：`NetLens.UI.Tests` 新增 `PrototypeParityTests`（`BuildRows` 22 / 10 项顺序与插件分组、`WithPageCapability` 降级、`HttpCurlBuilder`、`Find` 三模式、紧凑排列映射），`ContextMenuServiceTests` 新增 `TlsToolsContextMenuProvider` 用例；Debug / Release 全量 **1324/1324**，`node tools/doc-lint.js` 通过；Windows 桌面实机截图核对包行 22 项菜单（图标 / 快捷键 / 禁用原因 / 插件分组）、780×566 二进制查看器（头部 / 工具带 / 查找条 / 紧凑切换 / 选区信息 / 备注编辑与 chips / 图例）与载荷选区菜单 10 项。
> **落地现状（`v3.128`）**：右键 `packet.bookmark.toggle` 接真实存储（`packet_bookmarks` 表，schema v4），切换后通知 `BIN-1006` 并刷新菜单勾选态；`packet.filter.app` / `packet.filter.proto` 写入显示过滤器表达式（`app.name == "…"` 等）并应用；`acme.tls-tools` 两个插件命令由占位提示改为真实 TLS Certificate 握手解析（`TlsCertificateChain.Parse`）与 PEM 导出（`TlsCertificateChainWindow` + `SaveTextFileAsync`，`BIN-1007`），仅 TLS 1.3 加密握手的包会给出中文提示。

### 24.1 上下文菜单（右击 / 长按 / 键盘 / 溢出）

**（1）触发方式（`ContextMenuTrigger`，平台无关）**

| 触发 | 输入与场景 | 行为约定 | 主要平台 |
|---|---|---|---|
| `SecondaryClick` | 鼠标右键、触控板双指点击、macOS `Ctrl+Click` | 未选中的行先选中再弹菜单（桌面惯例）；鼠标位置为锚点；不改变过滤与包顺序 | Windows / Linux / macOS（外接鼠标时 Android 亦可用） |
| `LongPress` | 触屏长按 ≥ `LongPressMs=500` | 按下即启动计时；位移 > 8 dp 或抬手即取消；触发时给轻触反馈（震动/高亮），弹出后原点击事件被抑制 | Android / iOS / HarmonyOS（触屏桌面平板模式亦可） |
| `Keyboard` | `Apps/Menu` 键、`Shift+F10`、macOS `Ctrl+F2` | 焦点在包行、字节选区或卡片上时，以元素矩形为锚点弹出；菜单打开后焦点进入第一项 | 全部桌面；外接键盘的移动端 |
| `OverflowButton` | `⋯` 溢出按钮（详情头部、卡片更多） | 无可右键/不便长按时的兜底入口，始终可达；与右键产出同一 `ContextMenuModel` | 全部（移动端卡片详情内、可访问性场景） |

> 说明：v2.9 原型中桌面用 `contextmenu` 事件，移动端用 500 ms 长按；正式实现由 `IPlatformUiProfile` 提供 `ContextMenuTrigger` 与 `ContextMenuKeyMap`，UI 渲染器读取后注册输入，不在 ViewModel 写平台分支。

**（2）分层归属（禁止跨层）**

| 层 | 类/组件 | 职责 | 禁止 |
|---|---|---|---|
| 内核 | `NetLens.Kernel.Menus`（§3.9） | 模型（`ContextMenuTarget`/`ContextMenuItem`/`ContextMenuSection`/`ContextMenuModel`）与契约（`IContextMenuProvider`/`IContextMenuRenderer`） | 不实现菜单构建顺序、不引用 UI 类型、不写平台判断 |
| 模块 Plugins | `PluginManifest.contextMenus` → `PluginContextMenuProvider` → `IPluginCommandHandler` | 把插件声明的菜单项按权限/配额贡献出来；命令执行在 `Background` 通道且超时隔离 | 不得内联脚本/URL/HTML；不得使用 `Danger` 分区；不得越过 `CommandId` 白名单 |
| 模块 Platform | `IPlatformUiProfile.ContextMenuTrigger/ContextMenuKeyMap` | 声明各端默认触发、快捷键与菜单外观档案 | 不在 Platform 里拼菜单业务项 |
| 服务 | `ContextMenuService` + `PacketContextMenuProvider` / `PayloadSelectionContextMenuProvider` / `AppContextMenuProvider` / `ExchangeContextMenuProvider` + `ContextMenuCommandCatalog` | 校验目标 → 收集核心/插件 provider → 去重/排序/裁剪/可用性计算 → 输出唯一 `ContextMenuModel`；命令目录（ID/标题/分组/快捷键/条件/是否危险/是否需确认） | 不执行命令、不访问剪贴板/窗口、不写业务逻辑 |
| 应用 | `ShowContextMenuUseCase`、`InvokeContextMenuCommandUseCase` | 执行时二次校验权限/能力/模块/目标；把 `CommandId` 路由到既有用例并返回 `ContextMenuEffectDto` | 不直接操作 UI 控件；不绕过既有用例直接调模块 |
| UI | `ContextMenuController` / `ContextMenuViewModel` + 各端 `IContextMenuRenderer` | 渲染（平台原生外观）、键盘导航与读屏语义、按 `Effect` 打开视图/对话框、写剪贴板或刷新 | 不在控件里硬编码菜单项或业务判断；不直接引用 `NetLens.Services` |

**（3）核心命令目录（`ContextMenuCommandCatalog`，节选）**

| CommandId | 显示名 | 分组（Section） | 作用目标 | 默认快捷键 | 执行路由（既有用例/服务） | 可用条件（不可用时 `DisabledReason`） |
|---|---|---|---|---|---|---|
| `packet.open.detail` | 查看详情 | `Primary` | `PacketRow` | `Enter` | UI 选中该行并聚焦详情 | 目标存在 |
| `packet.binary.open` | 查看二进制与文本… | `Primary` | `PacketRow` | `Ctrl+Shift+B`（macOS `⌘⇧B`） | `Effect=OpenView(BinaryViewer, source=RawFrame)` | 包已入库且原始字节可读（否则说明“仅元数据可用”） |
| `packet.bookmark.toggle` | 添加/移除书签 | `Primary` | `PacketRow` | `Ctrl+D` | `PacketMenuHooks.ToggleBookmark` → `ManagePacketBookmarksUseCase.ToggleAsync`（`IBookmarkStore` · `packet_bookmarks` 表，`BIN-1006`） | 会话可写且包已入库 |
| `packet.copy.summary` | 复制包摘要 | `Copy` | `PacketRow` | `Ctrl+C` | 摘要文本（序号/时间/应用/协议/源→目的/长度/归属） | 目标存在 |
| `packet.copy.hex` | 复制字节（Hex） | `Copy` | `PacketRow` / 选区 | `Ctrl+Shift+H` | `PacketBinaryViewService.FormatSelectionAsync(HexWithOffsets)` | 原始字节可读 |
| `packet.copy.text` | 复制文本（ASCII/UTF-8） | `Copy` | `PacketRow` / 选区 | — | `FormatSelectionAsync(Text)` | 文本列可解码（Auto 回退后仍可复制） |
| `packet.copy.carray` | 复制为 C 数组 | `Copy` | `PacketRow` / 选区 | — | `HexFormat.ToCArray`（每 12 字节换行） | 原始字节可读 |
| `packet.copy.base64` | 复制为 Base64 | `Copy` | `PacketRow` / 选区 | — | `FormatSelectionAsync(Base64)` | 原始字节可读 |
| `packet.copy.curl` | 复制为 curl | `Copy` | `PacketRow` | — | 由解码后的 HTTP 请求生成 | 仅解码成功的 HTTP 请求（否则“非 HTTP 请求或未解码”） |
| `packet.note.add` | 添加备注… | `Modify` | `PacketRow` / 选区 | `F2` | `Effect=OpenDialog(NoteEditor, anchor)` → `ManagePacketNotesUseCase` | 存储可写 |
| `packet.knowledge.query` | 在知识助手中查询 | `Inspect` | `PacketRow` | — | `Effect=OpenView(KnowledgePanel, packetId)` → `QueryPacketKnowledgeUseCase` | Knowledge 模块可用（否则建议安装/启用） |
| `packet.trait.explain` | 解读包特性 | `Inspect` | `PacketRow` | — | `QueryPacketKnowledgeUseCase.GetPacketTraitsQuery` | 同上 |
| `packet.analyze.ai` | AI 协助分析 | `Inspect` | `PacketRow` | — | `AnalyzeTrafficUseCase(scope=packet)`；Ai 不可用时降级离线分析 | Ai 模块可用或离线分析可用（`OfflineOnly` 恒可用） |
| `packet.modify.draft` | 基于此包生成改包草案… | `Modify` | `PacketRow` | — | `Effect=OpenDialog(ModificationWorkbench, sourcePacketId)` → `ModifyTrafficUseCase.Plan`（**只出草案，不执行**） | Rules 改包通道可用；只读会话提示“不可改包” |
| `packet.filter.app` | 按应用筛选 | `Filter` | `PacketRow` | — | `FilterExpressionBuilder.ByApp(app)` → 显示过滤器 `app.name == "…"` | 包有应用归属（菜单项显示进程名） |
| `packet.filter.proto` | 按协议筛选 | `Filter` | `PacketRow` | — | `FilterExpressionBuilder.ProtocolKeyword(protocol)` → 显示过滤器（`http` / `http2` / `tls` 等） | 协议已识别 |
| `session.follow` | 追踪所属流 | `Filter` | `PacketRow` / `ExchangeRow` | `Ctrl+Shift+F` | `FollowStreamUseCase` → `FlowStreamViewModel` | 流可定位 |
| `packet.export.selected` | 导出所选包… | `Export` | `PacketRow` | — | `Effect=OpenDialog(Export, packetIds)` → `ExportDataUseCase` | 会话已持久化 |
| `payload.binary.open` | 在字节查看器中查看选区… | `Primary` | `PacketPayloadSelection` | — | `OpenView(BinaryViewer, packetId, source, selStart, selLen)` | 选区有效且来源可读 |
| `payload.copy.hex` | 复制选中 Hex（不带偏移） | `Copy` | `PacketPayloadSelection` | `Ctrl+C` | `FormatSelectionAsync(HexPlainAscii)` | 选区有效 |
| `payload.copy.hex.offsets` | 复制选中 Hex（带偏移） | `Copy` | `PacketPayloadSelection` | — | `FormatSelectionAsync(HexWithOffsets)` | 选区有效 |
| `payload.copy.text` | 复制选中文本 | `Copy` | `PacketPayloadSelection` | — | `FormatSelectionAsync(Text)` | 选区有效 |
| `payload.copy.carray` / `payload.copy.base64` | 复制为 C 数组 / Base64 | `Copy` | `PacketPayloadSelection` | — | `HexFormat.ToCArray` / `FormatSelectionAsync(Base64)` | 选区有效 |
| `payload.field.explain` | 这段字节是什么？（字段帮助） | `Inspect` | `PacketPayloadSelection` | `F1` | `QueryPacketKnowledgeUseCase.GetFieldHelpQuery`（按分区/字段偏移定位） | Knowledge 可用；无匹配字段时退化为“未识别区间”说明 |
| `payload.note.add` | 为选区添加备注… | `Modify` | `PacketPayloadSelection`（含查看器 Hex/文本选区，v2.9.1） | — | `ManagePacketNotesUseCase.AddPacketNote(NoteAnchor(ByteRange, Offset, Length))`；查看器内打开选区备注编辑条 | 存储可写且选区有效（Hex/文本选区共用同一 `ByteRange` 锚点） |
| `payload.modify.draft` | 用此选区生成改包草案… | `Modify` | `PacketPayloadSelection` | — | `ModifyTrafficUseCase.Plan`（`ReplaceRange(offset, length, data=selection)` 预填） | 改包通道可用；只生成草案，仍需校验/预览/确认 |
| `payload.find.next` | 查找下一处相同字节 | `Inspect` | `PacketPayloadSelection` | `F3` | 会话内搜索字节序列；在查看器内等价于按当前选区 Hex 查下一处并选中 | 选区长度 1–64 字节 |
| `viewer.find.open`（v2.9.1） | 在字节查看器中查找… | `Inspect` | `BinaryViewer` / `PacketPayloadSelection` | `Ctrl+F`（macOS `⌘F`） | `Effect=FocusFindBar`（打开查找条并聚焦输入框；已打开则全选查询） | 字节查看器已打开 |
| `viewer.find.next` / `viewer.find.prev`（v2.9.1） | 下一处 / 上一处命中 | `Inspect` | `BinaryViewer` | `F3` / `Shift+F3`（查找框内 `Enter` / `Shift+Enter`） | 在 `FindHits` 中循环、移动选区并滚动到当前命中 | 查找条已打开且查询有效；无命中时提示“0 结果”不报错 |

> 其它目标（`AppChip` / `ExchangeRow` / `FlowItem` / `SessionItem` / `RuleItem` / `PluginItem`）由各自 provider 贡献，遵循同一目录与 Section 规则；插件贡献项全部落在 `Plugin` 分区且 `Owner != core`。

**（4）构建与执行流程**

```mermaid
flowchart TD
    A["用户触发：右键 / 长按 500ms / 键盘菜单键 / ⋯ 按钮"] --> B["ContextMenuController.OpenAsync(target, trigger, anchor)"]
    B --> C["ShowContextMenuUseCase: 校验目标（存在性 / 选区在包内 / 长度合法）"]
    C --> D["ContextMenuService.BuildAsync"]
    D --> E1["核心 providers（0-99，同步纯函数，预算 5ms）"]
    D --> E2["插件 providers（100+，已授权且声明 contextMenus，预算 20ms）"]
    E1 --> F["归一：按 CommandId 去重（核心优先）→ 排序（Section, Order, Label）→ 裁剪（核心 ≤24 / 插件 ≤6 / 子菜单 ≤1）"]
    E2 --> F
    F --> G["可用性计算：能力 / 已加载模块 / 权限 / 目标状态 → Disabled 必带原因"]
    G --> H["ContextMenuModel（含 Degraded / Warnings）"]
    H --> I["IContextMenuRenderer.ShowAsync（平台原生菜单 / 动作表）"]
    I -->|Esc / 点击外部| Z["关闭，焦点归还触发元素"]
    I -->|选中 item| J["InvokeContextMenuCommandUseCase.Invoke(commandId, target)"]
    J --> K{"执行时二次校验：命令存在 / 权限 / 能力 / 目标仍有效"}
    K -->|否| X["返回失败 + CTX-3001，无副作用，UI toast 原因"]
    K -->|是| L["路由到既有用例（笔记 / 知识 / 分析 / 改包草案 / 导出 / 筛选 / 字节格式化）"]
    L --> M["ContextMenuInvokeResultDto(Effect: OpenView / OpenDialog / CopyText / ApplyFilter / OpenBytes / Exported)"]
    M --> N["UI 执行 Effect：打开视图或对话框、写剪贴板、刷新；记 CTX-1002"]
```

**（5）平台呈现规范（`IContextMenuRenderer` 实现差异）**

| 平台 | 默认触发 | 组件与外观 | 项密度 / 圆角 | 键盘与无障碍 |
|---|---|---|---|---|
| Windows（Fluent） | 右键、Menu 键、`Shift+F10`、平板长按 | Avalonia `MenuFlyout`（Fluent 主题）：图标 + 标题 + 快捷键右对齐；按 Section 插入分隔线；危险项红色文字 | 项高 28–30 dp；圆角 `--ctrl-radius`(4) 容器 8；阴影 `flyout` | ↑↓ 循环、Home/End、Enter、Esc、首字母；焦点环可见；读屏读 `role=menu/menuitem` |
| Linux（Adwaita） | 右键、`F10`、触屏长按 | popover 风格菜单：内容留白 6 px、分隔线 1 px；快捷键右对齐；无阴影重绘（只用 1 px 描边） | 项高 32–34 dp；圆角 12；焦点环 2 px accent | 同上 |
| macOS | 右键、`Ctrl+Click`、双指轻点、`Ctrl+F2` | 半透明材质（vibrancy）菜单：圆角 6、主项默认无图标、快捷键用 `⌘⇧B` 符号右对齐、选中项 accent 高亮 | 项高 24 dp；内边距 5 px 8 px | 同上；VoiceOver 读菜单名与快捷键；Esc 关闭 |
| Android（Material 3） | 长按 500 ms（触屏）；外接鼠标右键 | 触屏：`ModalBottomSheet` 动作表（顶部拖拽条 + 标题“包 #1042 · TLS 1.3” + 56 dp 列表项，危险项 `error` 色）；鼠标：`PopupMenu`（圆角 12） | 项高 56 dp；底部表顶部圆角 28 | 读屏播报标题与项；触控目标 ≥ 48 dp；返回手势/Esc 关闭；震动轻反馈 |
| iOS | 长按 500 ms；`⋯` 按钮 | SwiftUI `.contextMenu` / `UIContextMenuInteraction`：预览卡片（包摘要缩略）+ 圆角 12 模糊菜单；项高 44 pt；危险项 destructive 红色 | 项高 44 pt；圆角 12 | VoiceOver 读“包 1042 上下文菜单”；触觉 `impactMedium`；Esc/点外部关闭 |
| HarmonyOS | 长按 500 ms；`⋯` 按钮 | `bindContextMenu` 响应式菜单（预览 + 列表）或半模态动作表；圆角 16、项高 48 vp、前置图标 | 项高 48 vp；圆角 16 | 读屏、触控 ≥ 48 vp、返回手势 |

**（6）选项默认值与预算（`ContextMenuOptions`）**

| 参数 | 默认 | 说明 |
|---|---|---|
| `LongPressMs` | 500 | 触屏长按判定；位移阈值 8 dp（实现常量） |
| `CoreBudgetMs` / `PluginBudgetMs` | 5 / 20 | 核心 providers 同步完成；插件 providers 并行且合计 20 ms；超时跳过并 `Degraded` |
| `MaxCoreItems` / `MaxPluginItems` | 24 / 6 | 超限截断（核心按 Section+Order 保留前 24；插件只留优先级最高的 6 项并在 `Warnings` 记录） |
| `MaxSubMenuDepth` | 1 | 只允许一层子菜单（如“复制为…”） |
| `MaxLabelChars` | 40 | 文案超长截断加 `…`，完整文本进 tooltip/读屏 |
| `MaxPluginCommandTimeoutMs` | 2000 | 插件命令（`IPluginCommandHandler`）执行超时；在 `Background` 通道运行，失败只影响该项 |
| 菜单缓存 | 不缓存 | 每次触发重算（≤ 5 ms）；若菜单打开期间包数据/权限版本变化，`ContextMenuViewModel` 标 stale 并在下次触发重算 |

**（7）插件贡献规则（安全与配额）**

```json
{
  "id": "acme.tls-tools",
  "contextMenus": [
    {
      "target": "PacketRow",
      "section": "Plugin",
      "items": [
        { "commandId": "acme.tls.chain", "label": "查看 TLS 证书链（ACME）", "icon": "shield", "requires": ["ReadPackets"], "when": "protocol=tls" },
        { "commandId": "acme.tls.export-pem", "label": "导出证书 PEM（ACME）", "icon": "download", "requires": ["ReadPackets"], "when": "tls.record=Certificate" }
      ]
    },
    {
      "target": "PacketPayloadSelection",
      "section": "Plugin",
      "items": [
        { "commandId": "acme.bytes.decode", "label": "用 ACME 解码器解析选区", "icon": "cube", "requires": ["ReadDecryptedPayload"] }
      ]
    }
  ]
}
```

1. 插件菜单项**只能**引用插件自己注册的 `IPluginCommandHandler`（或声明式动作 `openPanel` / `copyText`（模板占位符受限：仅 `{hex}`、`{text}`、`{offset}`、`{length}`）/ `invokeBackend`）；不得写内联脚本、URL、HTML、任意外部图标。
2. `section` 只允许 `Plugin`；`Danger` 分区禁止插件使用；插件项恒排在核心项之后，不与核心 `CommandId` 冲突（冲突即丢弃并记 `CTX-2001`）。
3. 权限：`requires` 必须已被授权（`ReadPackets` / `ReadDecryptedPayload` / `ProposeModification` 等，§14.5）；未授权项不展示（不是禁用，避免泄露能力面）。
4. 配额：每插件 ≤ 6 项、文案 ≤ 40 字符、命令超时 2 s、`Background` 通道；执行失败记 `CTX-2002` 并只 toast 该项原因。
5. `when` 仅支持受限表达式（`protocol=`、`app=`、`tls.record=`、`owner=`、`hasSelection=true`），由 `ContextMenuService` 内建求值器解析，**不执行任意脚本**（与 `Declarative` 插件的安全边界一致）。

**（8）键盘、读屏与交互细节**

| 输入 | 行为 |
|---|---|
| `↑` / `↓` | 在当前可选项间循环移动高亮（跳过 `Disabled` 与分隔线） |
| `Home` / `End` | 第一项 / 最后一项 |
| `Enter` / `Space` | 执行高亮项；`Danger` 项先弹二次确认 |
| `Esc` | 关闭菜单（不执行），焦点回到触发行或选区 |
| 首字母 | 跳转到以该字符开头的下一项（200 ms 内连续输入做前缀匹配） |
| `→` / `←` | 进入子菜单 / 返回上级（仅 `Children` 非空项） |
| 右键未选中行 | 先选中该行，再弹菜单（不改变过滤表达式与滚动位置） |
| 菜单打开期间数据变化 | 菜单项不动态变化；关闭后按“数据版本”决定是否重算；不因新包到达而自动关闭 |

> 无障碍语义：桌面实现 `role="menu"` / `role="menuitem"`、`aria-haspopup="menu"`、`aria-expanded`、`aria-disabled` 与 `aria-describedby`（禁用原因）；移动端把动作表标题与项读屏播报（原型用语义标签模拟）。

### 24.2 包的二进制与文本对照查看

> **落地现状（`v3.28`，桌面最小闭环）**：详情坞「字节」页签把既有 `LoadPacketHexAsync` 数据源升级为本文的行格式——`HexDumpFormatter` 复用 Kernel `HexFormat`（`ToHex` 每字节 2 位 + 空格、8 B 分组；`ToText` 逐字节列映射、不可打印为 `·`；`FormatOffset` 8 位偏移），并补**行号列**与**两行表头**（`行号` / `偏移` / `Hex（每字节 2 位 + 空格）` / `文本（ASCII）` + `00…0F` 字节序号标尺，中文列名按显示宽度补齐，保证与数据列逐列对齐）。行宽固定，因此文本选区的字符索引经 `TryMapSelection` 纯算术映射回字节区间：底部选区信息条显示 `偏移 0x起始–0x结束 · N B · 十六进制 · 文本「…」`，「复制」在有选区时复制选中字节的十六进制、无选区复制整份转储。**每行字节 8 / 16 / 32** 三档芯片即时重排（行号、偏移与字节序号标尺同步重算，旧选区清空）；**查找条**按（10）的自动规则解析查询（去 `0x` / 空白 / 逗号后全为十六进制且偶数位，且原文含分隔或 `0x` 或长度 ≥ 4 走 Hex，否则按查询的 UTF-8 字节），在当前窗口内不重叠匹配、上限 500（截断显示 `+`），计数显示 `n/m`，`↑` / `↓` 循环回绕并选中命中字节、滚到对应行（行高按文本块实际高度推算，不按字体估算）。查找命中字节 ↔ Hex 列字符区间由 `TrySelectRange` 纯算术换算，与 `TryMapSelection` 互逆。**文本列编码 Auto / ASCII / UTF-8 / Latin-1** 与 **Hex 大小写** 芯片即时重排：编码回退按整窗判一次（Auto 严格 UTF-8 不通过则回退 Latin-1，表头标注「回退」，§24.2 B6），大小写同时作用于行内 Hex、选区信息条与复制结果（字节序号标尺恒为大写）。**偏移基数 `0x` / `dec`** 芯片切换偏移列（十六进制 8 位补零 / 十进制右对齐，列宽不变，表头与字节序号标尺无需重算），选区信息条的偏移区间随基数显示（`0x0010–0x0011` 或 `16–17`）。**查找条按需显示**：`Ctrl+F` 切到字节视图并打开（输入框聚焦、内容全选），`F3` 下一处命中（未打开时先打开），`Esc` 关闭并清空选区；手势经 `IShortcutService` 登记，同手势同命令在注册表内去重（三个页面的详情坞各登记一次不报冲突），`MainWindow` 手势表改为返回 `bool` 的处理器——由 `Root.IsEffectivelyVisible` 判定哪个详情坞响应，不适用即让位给后续处理器。
> **多字节来源（`v3.25`）**：字节视图在编码芯片上方新增**来源芯片** `原始帧 / 载荷 / 重组流 / 明文 / 改包预览`；切换来源即清空选区、按新来源重读当前包并把滚动复位到顶部（每个来源有自己的 0 偏移，§24.2（2）），不可用来源只显示原因（B4）。`GetPacketHexUseCase` 增 `ByteViewSource` 参数：`TransportPayload` 的起点 = 传输层节点头之后，长度按 `tcp.len` / `udp.length` 字段取并夹到捕获长度内，头部信息显示「载荷起点 = 帧内偏移 0x…」；`ReassembledStream`（`v3.129` 接入，见本节「重组流来源」）、`DecryptedAppLayer`（未接入解密，遵守明文最小暴露）、`ModifiedPreview`（仅改包工作台提供）以及 IP 分片 / 空载荷包一律 `Unavailable` + 原因，不渲染伪数据。
> **`.bin` 导出（`v3.26`）**：字节视图动作区在「复制」旁新增「导出 .bin」：有选区只导出选中字节、无选区导出当前来源已加载窗口的全部字节（单窗上限 4096 B）；路径经 `IFilePickerService.PickSaveAsync`（`*.bin`）选择，取消不动作，成功后头部信息回显「已导出 N B · 文件名」，不写日志、不展示明文以外内容。
> **协议分区色带（`v3.27`）**：编码芯片行新增「色带」开关（默认开）。分区只取已解析层的**起始偏移**：链路头到网络头、网络头到传输头、传输头按 `tcp` / `udp` 头长收尾，之后到帧尾为应用层；换算到当前来源的 0 偏移并裁剪，完全落在窗口外的丢弃。Hex 列按分区 token 的 16% tint 上色（`HexDumpFormatter.Band` 给字符区间，详情坞用 `Inlines` 的 `Run.Background` 渲染），色带不跨行合并，同一分区字节间的空格并入色带；底部图例列出色块与区间，点击即选中该分区字节并把滚动带到其所在行，选区信息条同步。文本列同步着色见 `v3.30`，逐字节悬停提示见 `v3.31`，填充区见 `v3.32`。
> **文本列同步着色（`v3.30`）**：`Band` 增 `textColumn` 开关，同一分区映射同时产出文本列字符区间（每字节 1 字符、无分隔符、行尾留白不染），详情坞把两组区间按字符位置合并排序后用同一 tint 渲染，色带开关一次管两列。
> **逐字节悬停提示（`v3.31`）**：`HexDumpFormatter.TryByteAt` 由字符索引反查字节（Hex 列按槽位、文本列 1 字符 1 字节；表头、标尺、行号 / 偏移列、行尾竖线与留白都不命中），详情坞在 `PointerMoved` 时用 `TextLayout.HitTestPoint` 取字符位置，`ToolTip` 显示 `偏移 · 十六进制 · 协议分区 · 字符`；指针离开文本块即清空。
> **填充区（`v3.32`）**：`DeclaredFrameEnd` 取网络层声明的报文结束位置（IPv4 `ip.len`、IPv6 `40 + ipv6.plen`），应用层止于该位置、其后的捕获字节归 `Padding`；声明字段缺失时不产出填充区。`RegionLabel` 显示「填充」，色块走 `TagPurpleBg`，图例与选区行为与其余分区一致。
> **行内标记与备注删除（`v3.34` / `v3.35`）**：`HexDumpFormatter.Marks` 与色带共用字节→字符映射，备注覆盖的字节在 Hex 列与文本列加下划线（`Run.TextDecorations`），与色带背景可叠加；chip 右侧 `×` 删除备注，删除 / 添加都发 `PacketNoteChanged`，各页面详情坞按「包 + 来源」重读。
> **按窗口分页（`v3.36`）**：`GetPacketHexUseCase` 的 `offset` 决定窗口起点（默认 0），行字节芯片行尾「`◀ 窗` / `窗 ▶`」翻窗，头部显示 `窗口 0x起始–0x结束 · 共 N B`；窗口内色带、选区、查找、备注标记都按窗口重算。
> **实机校验（`v3.28`）**：在 Windows 桌面实机跑通「导入 `samples/demo.pcap` → 选包 → 字节页签」，取像素确认四段 tint 均已渲染（链路 `#E1E4E7` / 网络 `#DAE6F9` / 传输 `#F8E9CE` / 应用 `#D4EFE6`），图例四段均可见且点击即选中对应字节；「载荷」来源下只剩单段 `应用 0x0–0x48`。同轮修掉三处：构造期过早调用 `StyleRowChips()` 导致的启动崩溃、图例容器 `StackPanel` 横裁（改 `WrapPanel`）、头部列宽把行字节 / 基数芯片挤掉（末列改星号宽度 + 省略）。
> **选区备注（`v3.29`）**：Kernel 新增 `NoteAnchor(PacketId, Source, ByteRange)` / `PacketNote` 与 `INoteStore` 契约，`SqlitePacketNoteStore` 落会话库 `packet_notes` 表（`user_version` 1→2，随包级联删除）。详情坞字节页签底部为「`＋ 选区备注` + chips」行：有选区（拖选或查找定位）才打开单行编辑条，标题显示 `选区 0x起始–0x结束（N B）`，`Enter` 保存、`Esc` 取消，空文本不保存，写入失败（`STO-2005`）保留草稿并回显原因；chip 为 `0x起始–0x结束 · 文本摘要`（摘要单行化并截到 24 字符），点击即选中该 `ByteRange` 并滚到所在行。备注按 `pktId + source` 拉取（换来源、换包即重取，不串），日志只记位置元数据。`Esc` 改为逐层关闭：备注编辑条 → 查找条，都没有打开时让位。
> **跨窗备注跳转（`v3.39`）**：备注锚点、chip 区间与选区信息条统一为「来源 0 起」的绝对偏移；点 chip 时目标不在当前窗口内，先按 `WindowStartFor(offset)` 取包含它的那一窗起点并重读该窗，再换算成窗口内偏移选中，本窗内仍直接选中、不重读。
> **选区右键菜单（`v3.38`）**：字节视图的转储文本上挂 `ContextMenu`——`复制选中字节（Hex）` / `导出选中字节 .bin` / `＋ 选区备注`，三项都直接复用工具条已有的动作方法（选区映射、文件选择、备注编辑条不另写一套）；无选区时在 `Opening` 里取消，不弹空菜单。
> **真虚拟化控件与独立事件总线（`v3.43`）**：字节页签由整段 `SelectableTextBlock` + `Inlines` 改为自绘 `HexTextView`（`Control` + `ICustomHitTest` + `EffectiveViewportChanged`，只绘制视口内可见行，行高与字符宽构造期实测缓存），布局与命中抽成纯函数 `HexViewLayout`（可见行计算 / 行文本 / `ByteAt` / `CharIndexAt` / 色带·备注·选区切分，10 条单测）；色带、行内备注下划线、选区高亮、拖选、双击选字节、`Ctrl+C` / `Ctrl+A`、悬停命中、右键菜单、滚到行与跨窗备注行为保持不变。控件落在 `NetLens.UI`（Kernel 保持零 UI 依赖，未新增 Kernel 侧 `HexTextView`）；备注增删由独立 `IAppEventBus.NoteChanged` 广播（`TypedAppEventBus` + `NetLens.Kernel.Events`）。
> **导出包载荷（对齐主文档 v3.37）**：字节视图右键菜单新增「导出包载荷」子菜单——Hex 文本（`.hex`）/ Base64（`.b64`）/ 原始字节（`.bin`）/ 文本（`.txt`），经 `IFilePickerService.PickSaveAsync` 选路径后调 `MainViewModel.ExportPacketPayloadAsync` → `ExportPayloadUseCase.ExecutePacketAsync`（`PayloadExportService` 用 `ByteViewSource.TransportPayload` 取载荷、`TextPayloadExporter` 格式化、临时文件 + 原子替换写盘）；成功后头部信息回显「已导出载荷（格式）· 文件名」，失败走状态条「失败：导出载荷」；纯 ACK 等空载荷按 `app.payload.unavailable` 提示原因。
> **重组流来源（`v3.129`）**：来源下拉「重组流」对 TCP 包可用——字节 = 该包所在方向（`FlowKey` 同向为正向、对向为反向）的连续重组流，0 = 该方向流起点；单次查询按 `FlowId` 分页读同流包并用 `TcpStreamTracker` 重放 `TransportPayload.TryReadTcpSegment`（数据与 `FollowStreamService` 同口径），保留窗口上限 1 MB（超出只累加总长并注明「超出 1024 KB 上限仅保留前 N B」），仍按 4096 B 分窗返回。本包载荷贡献区间以 `ByteRegionKind.PacketContribution` 单段返回（裁剪到当前窗口，图例「本包 · 0x起点–0x终点（N B）」，色块 `AccentSoft`），不叠协议分区；`SourceNote` 显示「流内偏移 0x…（N B，正向/反向，0 = 流起点） · 流总长 N B」并按需追加「存在 n 处未补齐缺口」「乱序段（按序号归位）」「重传 / 重复段」「本包仅前 N B 在保留窗口内 / 本包字节未包含在保留窗口中」。`ByteWindow.FocusOffset` = 本包贡献起点：换包 / 换来源 / 首次进字节页时界面自动翻到包含它的窗口并滚到对应行；手动翻窗与备注跳转不触发聚焦。UDP、无流归属、纯控制段 / 空载荷返回 `Unavailable` + 中文原因（B4），不渲染伪数据。
> **协议详情区与协议树视觉改版（`v3.130`）**：包详情（独立窗口 `PacketDetailWindow` 与应用 / Web 工作台、面板工作台的内嵌详情坞共用 `DetailDock`）统一换装——头部为图标 + 包号 + 胶囊标签 + 「复制详情」描边按钮，元信息为 `SurfaceAlt` 键值卡（列间 1px 竖线，时间 / 流 / 长度等宽，结论与专家按语义着色）；「协议树 / 字节」为胶囊页签（激活 `AccentSoft` 底 + `AccentText` 字）；树面板为白底描边卡片，头部带含页签、统计（协议 / 字段 / 专家计数，坞宽不足自动隐藏）与带图标的「全展开 / 全折叠」。协议树行结构化：节点行 = 整行点击折叠 + 旋转矢量箭头 + 层级色过滤名徽标（`LayerKey`：链路灰蓝 / 网络蓝 / 传输琥珀 / TLS·QUIC 紫 / 应用绿）+ 半粗标题 + 弱化摘要 + 右侧 `off N · len M`；字段行 = 13px 层级缩进 + 1px 导线 + 可选中文本（过滤名 `AccentText` 半粗、值加粗、中文说明与 off/len 9.5 号弱化）；专家行 = 严重级着色底 + 胶囊标签 + 同色文字。折叠 / 展开逻辑与纯文本列格式（`ProtocolTreeRow.Text`）保持不变，`Flatten` / `Count` / `LayerKey` 为纯函数并由 `ProtocolTreeViewTests` 覆盖。
> **未做**：移动端触控长按选字节与移动端子集渲染（当前 `HexTextView` 仅桌面）。

**（1）目标与硬性不变量**

| # | 不变量 | 说明 |
|---|---|---|
| B1 | 同一字节坐标 | Hex 列与文本列严格共享 `ByteSelection(Offset, Length)`；文本字符只是字节范围的“显示映射”，不存在第二套偏移体系 |
| B2 | 只读默认 | 查看器不修改任何已捕获数据（存储 append-only）；修改只经改包草案 → `ModificationService.Validate/Preview/Execute`（§13） |
| B3 | 分页不整读 | 单次 `ByteWindow` 默认 4096 B、上限 64 KB；UI 按可见行虚拟渲染（桌面 ≤ 40 行、移动 ≤ 24 行）；大包/长流不整包读入 |
| B4 | 来源可解释 | 不可用来源（无密钥 / 未解密 / 未重组 / 隐私关闭 / 无原始字节）返回 `Unavailable=true` + 原因，不显示伪数据 |
| B5 | 明文最小暴露 | `DecryptedAppLayer` 默认关闭；开启需显式操作，带“已解密 · 仅本机显示”水印；不写日志/诊断包/崩溃报告，不随载荷进入遥测 |
| B6 | 编码可回退 | `Auto` 先严格 UTF-8 校验，失败回退 Latin-1 并置 `EncodingFallback=true`；不出现 `U+FFFD` 混排 |
| B7 | 列对齐 | 文本列每字节一列：可打印字符占本位、不可打印为 `·`、多字节字符占首字节列且续列空白，保证“第 n 列 = 第 n 字节” |
| B8 | 零新增模块 | 查看器只读已有字节源，不引入新模块；文本解码仅在 `Auto/Utf8/Latin1/ASCII` 内建，其余编码走 `Codecs` 已注册扩展 |
| B9 | **固定字节排版** | Hex 区每字节固定输出 **2 位十六进制 + 1 个空格**（`45 00 04 B6 …`）；`GroupSize=8` 时第 8 字节后再加 1 个空格（分组处共 2 个空格）；末字节后不留尾随空格；行末按 `BytesPerRow` 对齐留空，文本列起点不随末行字节数漂移 |
| B10 | **三列都有表头** | 偏移列、Hex 列、**文本列**都必须显示列头（`偏移` / `Hex（每字节 2 位 + 空格）` / `文本（ASCII/UTF-8）`），列头吸顶不随滚动消失；文本列头必须标明当前有效编码，编码回退时追加 `（回退：Latin-1）`；移动端文本作为行内副行展示时，副行前也显示 `文本` 标签 |
| B11（v2.9.1） | **行号 + 字节序号标尺表头** | 每行行首显示从 **1** 开始的 `行号`（`行号 = floor(Offset / BytesPerRow) + 1`，独立于偏移列；`ShowLineNumbers=false` 时整列隐藏）；Hex 列上方第二行吸顶表头显示 `00 01 … (BytesPerRow−1)` 字节序号标尺，与 Hex 字节**逐列对齐**（等宽 + 与字节相同的 `SpaceBetweenBytes` 间距与 `GroupSize` 分组间隙）；`BytesPerRow` 改为 8/16/32 时标尺与行号立即重排；移动端 8 字节/行标尺为 `00…07` 且同样对齐 |
| B12（v2.9.1） | **查找只定位、不改数据、不越源** | 查找仅对**当前来源**的已加载窗口（单窗 ≤ 64KB）匹配，不跨来源、不扫描整包/整条流；`Hex` 模式按字节序列精确匹配，`Text` 模式按查询的 UTF-8 字节序列匹配（多字节字符整字命中）；命中上限 `MaxHits=500` 并置 `Truncated`；查找只移动选区与滚动，不修改任何字节；非法 Hex 查询返回行内错误，不抛异常 |
| B13（v2.9.1） | **选区备注共享 `ByteRange` 锚点** | 从 Hex 选区或文本选区（含 UTF-8 多字节整字）添加的备注写入**同一** `NoteAnchor(Kind=ByteRange, PacketId, Offset, Length)`，不存在第二套锚点；备注 chip 显示偏移区间与文本摘要，点击即选中对应字节并滚动定位；备注文本只存用户输入，不自动嵌入字节/明文；切换来源时按 `pktId + source` 过滤显示 |

**（2）字节来源（`ByteViewSource`）与可用条件**

| 来源 | 内容 | `TotalLength` | 可用条件 | 典型用途 |
|---|---|---|---|---|
| `RawFrame` | 抓到的原始帧（WinDivert NETWORK 层原始 IP 包 / pcap 帧 / TUN IP 包） | 原始帧长度 | 该包保留了原始字节（Storage `packet.raw_bytes` 或内存环） | 校验首部字段、整体 Hex 核对、跨抓包方式对照 |
| `TransportPayload` | 去掉链路/IP/传输头之后的载荷（TCP/UDP 载荷） | 载荷长度（由字段偏移算出） | 包已解析且非 IP 分片（分片标注 `Unavailable`） | TLS 记录、HTTP/WS 载荷、DNS 报文 |
| `ReassembledStream` | TCP 重组流中该包贡献的字节区间（`ByteRegionKind.PacketContribution`，图例「本包」） | 该方向流总字节数（按序号归位去重，可能远大于单包；保留窗口 1 MB） | 包归属 TCP 流且带 TCP 载荷（无流归属 / 非 TCP / 纯控制段 / 空载荷返回 `Unavailable` + 原因） | 跨段消息、压缩/分块传输、大 JSON 文本 |
| `DecryptedAppLayer` | 已授权解密后的应用层明文区间 | 明文长度 | 会话/密钥已解锁 + 用户开启明文显示 + 隐私策略允许 | TLS/WS 明文、HTTP/2 头部与数据文本 |
| `ModifiedPreview` | 改包干跑后的字节（仅内存） | 预览长度 | 仅在改包工作台 / 轨迹上下文中由 `ModificationService.Preview` 提供 | 改包前后字节对照、校验修复后长度变化 |

> 每个来源有各自的偏移起点（例如 `TransportPayload` 的 0 = IP 头长度处；`ReassembledStream` 的 0 = 该方向流起点，正 / 反向各自从 0 起）。切换来源或换包时 UI 清空选区，并按来源给出的聚焦偏移（`ByteWindow.FocusOffset`，重组流 = 本包贡献起点）自动翻到包含它的窗口并滚到对应行；手动翻窗与备注跳转不触发聚焦。`ByteWindow.SourceNote` 用于显示来源说明（如“已解密 · 仅本机显示”或“流内偏移 0x004A00（73 B，正向，0 = 流起点） · 流总长 2700 B”）。

**（3）行布局、格式与示例**

```text
行号  偏移       Hex (每字节 2 位 + 空格，8B 分组)                      Text (ASCII / UTF-8)
               00 01 02 03 04 05 06 07  08 09 0A 0B 0C 0D 0E 0F
1     00000000  45 00 04 B6 1A 2B 40 00  40 06 6A 3F C0 A8 01 14  E..¶.+@.@.j?....
2     00000010  8E FA 48 0E D3 3C 01 BB  7F 2E 91 A4 80 18 01 F5  ..H..<..........
3     00000020  85 2C 00 00 01 01 08 0A  3C 21 9B 62 9A 2F 1C 40  .,......<!.b./.@
4     00000030  17 03 03 04 8A A1 F3 09  6B C2 4E 77 1D A8 5F 31  ........k.Nw.._1
```

| 规则 | 约定 |
|---|---|
| 行号列 | 从 **1** 开始连续递增（`LineNumber = Offset / BytesPerRow + 1`）；等宽右对齐，宽度按最大行号（至少 2 位）；与偏移列之间留 1 空格；`ShowLineNumbers=false` 时整列与列头隐藏（导出/复制格式不含行号） |
| 字节序号标尺 | Hex 列上方**第二行吸顶表头**：`00 01 … (BytesPerRow−1)`（十六进制大写、每字节 2 位），列宽与 Hex 字节一致，`SpaceBetweenBytes` 与 `GroupSize` 分组间隙同位置；标尺不参与选区、命中、备注；`BytesPerRow` 改变即重排（8 → `00…07`、16 → `00…0F`、32 → `00…1F`） |
| 偏移列 | 默认 8 位十六进制（`OffsetBase=16`，`Offset ≥ 0x1000000` 时扩到 8 位以上不截断）；`OffsetBase=10` 时右对齐十进制；`ShowOffsets=false` 时隐藏偏移列（连同列头） |
| Hex 列 | **每字节固定 2 位十六进制 + 1 个空格**（`45 00 04 B6` 而非 `450004B6`）；`SpaceBetweenBytes=true` 为默认，`false` 时紧凑排列（仅复制/极窄屏，列头标注“紧凑”）；`GroupSize=8`：第 8 字节后额外加 1 个空格（分组处共 2 个空格），分组间隙不计入字节列宽；大小写由 `UpperCase` 控制（默认小写）；行末不足 `BytesPerRow` 时右侧留空，保持 Hex 列与文本列起点对齐 |
| 文本列 | `ShowAscii=true` 时显示；`·` 表示不可打印（`< 0x20` 或 `= 0x7F`、控制字符）；可打印 ASCII `0x20–0x7E` 原样；`Auto/Utf8` 下合法 UTF-8 多字节序列按字符显示并占首字节列，续字节列为空；解码回退时全部按 Latin-1 显示 |
| 列头（表头） | **始终显示且吸顶**：第一行 `行号` / `偏移` / `Hex（每字节 2 位 + 空格）` / `文本（ASCII/UTF-8）`；第二行仅 Hex 列下方显示字节序号标尺 `00 01 …`（其余三列该行留空）；文本列有独立表头并与文本列左对齐，`文本` 后标注当前有效编码；`EncodingFallback=true` 时列头显示 `文本（回退：Latin-1）` 并在底部标注原因；`ShowAscii=false` 时整列与表头一起隐藏；移动端列头同样保留（不因窄屏隐藏文本表头与标尺） |
| 每行字节数 | 桌面默认 16（可 8/16/32）；移动默认 8（可切 16，横向滚动）；`BytesPerRow` 改变时偏移仍按行对齐、行号与字节序号标尺重排、选区清空；Hex 列宽 = `BytesPerRow × 3` 字符 + 分组间隙（8B 分组时 `⌊(BytesPerRow−1)/8⌋` 个字符），文本列宽 = `BytesPerRow` 字符 |
| 尾行 | 不足 `BytesPerRow` 时 Hex 与文本列右侧留空，不补 `00`；`HexLine.Bytes.Length` 即有效字节数；行号仍按该行显示 |
| 选区显示 | 选区背景 accent 半透明；与协议分区色叠加时提高 12% 不透明度并加 1 px accent 描边；**Hex 列与文本列同步高亮**；状态条显示 `偏移 0x0016–0x0017 · 2 字节 · 03 01 · 文本「…」`（文本片段按当前编码取选区对应字符，UTF-8 多字节取整字，最长 20 字符，超长追加 `…`） |
| 查找命中 / 当前命中（v2.9.1） | 所有命中在 Hex 字节与文本字符上同步加命中底色（与分区色/选区叠加时保持可辨）；**当前命中**额外加 1 px 强调描边/反色；`n/m` 计数显示在查找条；命中跨越 8B 分组间隙时按字节区间连续覆盖；UTF-8 文本命中覆盖整字（含续字节列） |
| 备注标记（v2.9.1） | 被备注覆盖的字节在 Hex 与文本列加行内标记（下划线/角标，不遮挡字节文本）；备注 chip 显示 `0x起始–0x结束 · 摘要`；点击 chip 选中该 `ByteRange` 并滚动定位；备注高亮与选区/命中可叠加 |
| 字体与行高 | 桌面 mono 11.5–12 px / 行高 20 px；移动 mono 11 px / 行高 22 px；只渲染可见行 + 上下各 1 行缓冲；**字节间空格用等宽字符宽度实现（不依赖字体 kerning）**；行号列与标尺使用同一 mono 字体与字号 |

**（4）协议分区色带（`ByteRegion`）**

| `ByteRegionKind` | 含义 | 生成来源 | 令牌键（`platform-tokens.json`） |
|---|---|---|---|
| `Link` | 链路层头（有以太网头时；WinDivert IP 层无） | 解析器输出字段偏移 | `regionLink` |
| `Network` | IP 头（IPv4/IPv6 + 扩展头） | IPv4/IPv6 字段 `HeaderLength` | `regionNetwork` |
| `Transport` | TCP/UDP 头（含选项） | `DataOffset` / UDP 长度 8 字节 | `regionTransport` |
| `TlsRecord` | TLS 记录头与记录体（含 WS 帧头） | TLS 解析器记录边界 | `regionTls` |
| `App` | 应用层数据（HTTP/2 帧、WS 载荷、明文等） | 应用层解析器或 `TransportPayload` 剩余 | `regionApp` |
| `Padding` | 填充 / 对齐 / 不解析尾部 | 校验和/填充字段 | `regionPadding` |

1. 分区**只从 Dissection 已产出的字段 `Offset/Length` 计算**（`IPacketByteSource.GetRegionsAsync` 或服务侧读取字段索引），不重复解析，也不改变解析结果。
2. 行内字节背景采用对应分区色的低饱和 tint（亮/暗各一套，见令牌）；悬停字节显示 tooltip：`偏移 0x0012 (18) · Network · IP 头`；悬停分区图例高亮整段；点击图例选中整段字节（`SelectBytesCommand`）。
3. `ReassembledStream` 不叠协议分区，只用 `PacketContribution` 标本包贡献区间（图例「本包」，色块 `AccentSoft`），其余流字节无色带；`ModifiedPreview` 只标“改动区间”（由 Diff 结果给出），不叠协议分区。

**（5）双向选区联动**

| 操作 | 结果 |
|---|---|
| 点击 Hex 某字节 | 选中 1 字节；状态条显示偏移/长度/Hex 值 + 对应文本片段 `文本「…」`；文本列对应字符同步高亮 |
| `Shift+点击` Hex 字节（或拖动） | 以起点到当前字节范围扩选；方向可正向/反向，`ByteSelection.Normalize` 归一 |
| 点击文本列某字符 | 选中该字符对应的字节范围：ASCII 1 字节；UTF-8 多字节字符 2–4 字节（整字符）；对应字节在 Hex 列同步高亮；状态条同步显示字节范围与文本 |
| `Shift+点击` 文本列 | 从锚点字符扩选到当前字符对应的字节末尾 |
| 选区右键 | 弹 `PacketPayloadSelection` 菜单（§24.1：复制 Hex/文本/C 数组/Base64、查询字段、生成改包草案、备注、查找下一处） |
| 查找命中 / 备注定位（v2.9.1） | 命中、当前命中、备注高亮在 Hex 列与文本列**同步呈现**；点击备注 chip 或查找上/下一处时，两列同时移动选区并滚动到可见位置（当前命中居中） |
| 换来源 / 改每行字节数 / 编码回退 | 清空选区（避免偏移错位）；改每行字节数时行号与字节标尺重排；换来源时按 `pktId+source` 重新载入备注与查找结果（查找结果随新来源重算，不跨来源复用） |
| 键盘（桌面） | 焦点在 Hex 区时：`←/→` 移动 1 字节、`Shift+←/→` 扩选、`PgUp/PgDn` 翻窗、`Ctrl+C` 复制 Hex；焦点在文本区时按字符移动并映射到字节；**v2.9.1**：`Ctrl/⌘+F` 打开/聚焦查找条、`F3`/`Shift+F3` 下一处/上一处、查找框内 `Enter`/`Shift+Enter` 步进、`Esc` 逐层关闭（查找条 → 备注编辑 → 查看器） |

**（6）查看器布局（桌面模态对话框 / 移动全屏）**

| 区域 | 桌面（约 720×540 dp，可停靠/记忆大小） | 移动（全屏 Sheet / 页面） |
|---|---|---|
| 头部 | `包 #1042 · TLS 1.3 · 1,206 B` + 来源下拉（原始帧 / 传输载荷 / 重组流 / 解密明文 / 改包预览，不可用项置灰带原因） + 关闭 | 返回箭头/关闭 + 标题 `包 #1042` + 来源选择（胶囊下拉） |
| 工具栏 | 每行字节 `8 · 16 · 32` 分段、大小写切换、格式化（2 位+空格/紧凑）、偏移基数 `16 / 10`、编码下拉 `Auto / ASCII / UTF-8 / Latin-1`、分区色带开关、**查找**（v2.9.1：开关查找条，`Ctrl/⌘+F`）、复制（下拉）、保存 `.bin` | 选项收进“选项”底部表（每行字节 / 大小写 / 格式化 / 编码 / 分区色带 / 明文显示 / 查找）；工具栏仅保留 复制、保存、查找、`⋯` |
| 查找条（v2.9.1） | 工具栏下方独立一行：输入框（占位 `查找 Hex（45 00 7f）或文本…`）+ 模式分段 `自动 / Hex / 文本` + 计数 `n/m`（无结果显示 `0 结果`，非法输入行内显示原因）+ 上一处 `↑` / 下一处 `↓` / 关闭 `×`；`Esc` 关闭并归还焦点 | 移动端同样位于选项下方、Hex 表头上方；输入框与按钮高度 ≥ 44 dp，模式分段可横向滚动；软键盘弹出时不遮挡计数与上下按钮 |
| 主区 | 四栏：**行号列**（固定宽，v2.9.1） + 偏移列（固定宽） + Hex 列（**每字节 2 位 + 空格**，8B 分组加 1 空格） + 文本列（**独立表头 `文本（编码）`**）；**两行吸顶表头**（第一行列名，第二行字节序号标尺 `00 01 … 0F`）；等宽；行虚拟化 + 滚动；右侧细滚动条带 1 MB 刻度提示 | 三栏（行号 + 偏移 + Hex，窄屏可关闭文本列仅看 Hex），默认 8 字节/行不横向滚动；**文本列仍保留 `文本（编码）` 表头**：以行内第二行或右下角浮层显示当前行文本（可选完整文本列横向滚动，表头随列吸顶）；字节序号标尺 `00…07` 与 Hex 列对齐保留 |
| 底部 | 选区信息条（偏移、长度、Hex 值、**对应文本「…」**）+ 来源说明/编码回退标记 + **选区备注 chips 与编辑条**（v2.9.1）+ **“添加选区备注”**按钮 + 图例（分区色块）+ 选区动作（复制 / 查询知识 / 生成草案） | 底部选区信息条（含文本预览）+ 备注 chips/编辑条 + 快捷动作（复制 / 查询 / 草案 / **添加备注** / 选区操作 `⋯`） |
| 关闭 | `Esc` 逐层关闭（查找条 → 备注编辑 → 查看器）/ 关闭按钮，焦点回到打开前的位置（详情面板、包行或菜单来源） | 返回手势 / 关闭按钮；查找条打开时返回手势先关闭查找条，再返回关闭查看器；焦点回到详情抽屉或包卡片 |

**（7）性能与资源预算**

| 场景 | 预算（P95） | 约束 |
|---|---|---|
| 首次打开（窗口 4096 B） | ≤ 30 ms | 只读 1 窗（+ 可选相邻预取 1 窗）；不含 GPU 绘制 |
| 翻页/滚动取窗（`GetWindowAtLineAsync`） | ≤ 15 ms | 行号→偏移 O(1)；窗口 ≤ 64 KB；复用行数组 |
| 切换来源 | ≤ 30 ms | 重新读窗口并重算分区；不重建整个查看器 |
| 选区格式化（64 KB） | ≤ 5 ms | `HexFormat` 纯函数；大选区按 64 KB 分块流式写出 |
| 查找（4 KB 窗口，v2.9.1） | ≤ 5 ms | `ByteSearch.Find` 纯内存逐字节匹配；命中 ≤ 500 并标 `Truncated`；跨窗由 `FindAsync` 逐窗（每次 ≤ 64 KB）循环，单次调用不整包读取 |
| 查找输入即时重算（v2.9.1） | 输入防抖 ≤ 150 ms；渲染 ≤ 16 ms | 只重算当前窗口与可见行；输入法组合期间不触发重算 |
| 选区备注渲染（v2.9.1） | ≤ 2 ms | 行内标记按可见行区间查表（按 `Offset` 排序 + 二分）；chip 列表 ≤ 200 条，超出折叠为“更多” |
| 内存 | 单窗口 ≤ 8 KB 字节 + ≤ 16 KB 行模型 | 数组池租用，关闭/换窗即归还；ViewModel 不持有整包字节 |
| 大包 / 长流 | — | `RawFrame` ≥ 1 MB 也只按窗口读取；`ReassembledStream`（v3.129）按流重放构建前 1 MB 保留窗口后按 4096 B 分窗返回（单次切换来源重放该流全部包，属已知取舍；超出上限只累加总长并标注） |

**（8）安全与隐私**

| 项 | 约定 |
|---|---|
| 解密明文 | 默认 `RevealDecrypted=false`；开启需用户显式操作，且会话已加载密钥、隐私模式允许；始终显示来源水印“已解密 · 仅本机显示”；不进入日志/诊断包/崩溃报告/遥测；导出 `.bin` 时若含明文需二次确认 |
| 复制 / 保存 | 复制只写系统剪贴板，不记内容日志；保存 `.bin` 走 `ExportDataUseCase`（沿用导出权限与隐私确认）；路径与大小写 `BIN-1002` 采样（无载荷） |
| 日志脱敏 | `CTX-*` / `BIN-*` 仅记录 `packetId`、`source`、`offset`、`length`、`format`、`elapsedMs` 等元数据；严禁包含字节内容或文本片段；**v2.9.1**：查找查询原文（可能含明文片段）与命中内容不落日志（`BIN-1003` 仅记模式、命中数、截断与耗时）；选区备注文本不落日志（`BIN-1004` 仅记 `packetId/source/offset/length`），备注内容只存 `INoteStore` |
| 查找与备注（v2.9.1） | 查找仅在当前来源已加载窗口内进行，不跨会话/不读未加载归档；`Text` 模式查询以 UTF-8 字节序列匹配，不把查询发送到任何网络/LLM；备注锚点只记偏移与长度，不自动复制明文；`DecryptedAppLayer` 来源上的备注导出时随明文隐私确认 |
| 插件 / 远程 | 插件读字节需 `ReadPackets`，解密明文需 `ReadDecryptedPayload`；远程协议（§23.3）只开放 `packet.bytes` 窗口命令（带 `MaxBytes` 上限与速率限制），`RevealDecrypted` 需客户端显式开启并由 CoreHost 按设备令牌授权；未授权返回 `Unavailable` 而非错误 |
| 会话隔离 | 字节查看仅限当前有权限的会话/包；包被过滤或删除后旧窗口句柄失效（`GetWindowAsync` 重新校验） |

**（9）与改包、知识助手的衔接（明确边界）**

| 衔接 | 行为 | 明确不做 |
|---|---|---|
| 选区 → 改包草案（`payload.modify.draft`） | 带 `Offset/Length/Data` 调用 `ModifyTrafficUseCase.Plan`，在 `ModificationWorkbenchViewModel` 预填 `ReplaceRange` 操作，随后仍需 `Validate/Preview`（干跑）与确认执行（§13.4） | **不在查看器内提供“编辑 Hex 并直接生效”**；不绕过 `ModificationService` 写入原始字节；不支持原地修改 `RawFrame` |
| 选区 → 知识助手（`payload.field.explain`） | 按 `ByteRegion` 与协议树字段偏移定位字段，调用 `QueryPacketKnowledgeUseCase.GetFieldHelpQuery`，回答带引用；无匹配字段时说明“未识别区间：偏移 0x… 长度 N” | 不把字节内容发送给 LLM（除非用户显式选择并符合隐私设置；默认离线回答） |
| 选区 → 备注（`payload.note.add`） | `NoteAnchor(Kind=ByteRange, PacketId, Offset, Length)` 备注显示在详情与查看器选区条（chips）；Hex 选区与文本选区写入同一锚点；点击 chip 跳转到对应字节并选中；查看器内直接弹出备注编辑条（Enter 保存 / Esc 取消） | 不在备注里自动嵌入明文内容（引用偏移即可）；备注文本不进入日志 |
| 选区 → 查找 | `payload.find.next` 在会话已加载包的原始字节里按字节序列查下一处，命中后打开查看器并选中；查看器内 `Ctrl/⌘+F` 打开查找条（自动/Hex/文本），`F3`/`Shift+F3` 循环 | 不跨会话、不扫描未加载的归档文件（需先打开会话）；不跨字节来源复用命中 |

**（10）查找（`ByteFindQuery`，v2.9.1）**

| 项 | 约定 |
|---|---|
| 打开 / 关闭 | `Ctrl+F`（macOS `⌘F`）或工具栏“查找”按钮打开并聚焦输入框（已打开则全选查询）；`Esc` 关闭查找条（不影响选区与滚动）；`viewer.find.open` / `viewer.find.next` / `viewer.find.prev` 命令（§24.1） |
| 模式 | `自动`（默认）：去 `0x` 前缀、空白与逗号后全为十六进制且长度为偶数，且原文含空白或 `0x` 或有效长度 ≥ 4 时按 **Hex**，否则按 **文本**（UTF-8 字节）；`Hex`：强制按十六进制字节序列（非法或奇数位 → 行内错误 `Hex 查询需为偶数位十六进制（如 45 00 7f）`）；`文本`：按查询的 UTF-8 字节序列匹配，可区分大小写（默认区分） |
| 匹配规则 | `Hex` 精确字节匹配；`文本` 按 UTF-8 字节序列匹配，命中覆盖完整多字节字符（2–4 字节整字，含续字节列）；非重叠推进；仅当前来源的已加载窗口（单窗 ≤ 64 KB），命中上限 `MaxHits=500`（超出置 `Truncated=true` 并显示 `500+`） |
| 计数与导航 | 查找条显示 `n/m`（当前第 n 处 / 共 m 处；无结果显示 `0 结果`）；`Enter` / `F3` / `↓` 下一处、`Shift+Enter` / `Shift+F3` / `↑` 上一处，循环回绕；命中后自动选中该字节区间（`ByteSelection`）并滚动使当前命中居中；Hex 与文本两列同步高亮（当前命中强调描边） |
| 状态与联动 | 修改查询/模式/每行字节数/来源时重算：改行宽只重排不改命中；换来源按新来源重算并清空旧命中；输入法组合期间不重算；查询输入防抖 ≤ 150 ms |
| 错误与边界 | 空查询不报错（`0 结果` 不显示）；非法 Hex 行内提示且不清空已有命中之外的选区；查询长于窗口 → `0 结果`；越界命中不产生；不修改任何字节（B2/B12） |

**（11）选区备注（`NoteAnchor(ByteRange)`，v2.9.1）**

| 项 | 约定 |
|---|---|
| 入口 | 选区右键 `payload.note.add`、底部“添加选区备注”按钮、移动端动作条“添加备注”；无选区时提示先选择字节/字符 |
| 锚点 | `NoteAnchor(Kind=ByteRange, PacketId, Offset, Length)`（`Offset` 为当前来源起点相对偏移）；Hex 选区与文本选区（UTF-8 整字）写入**同一**锚点；与详情面板的备注列表同源（`ManagePacketNotesUseCase` / `INoteStore`） |
| 编辑 | 查看器底部弹出单行编辑条：显示 `选区 0x起始–0x结束（N B）` + 输入框（≤ 200 字符）+ 保存 / 取消；`Enter` 保存、`Esc` 取消；空文本不可保存并提示；保存失败保留草稿 |
| 显示与定位 | 行内：被备注覆盖的字节在 Hex 列与文本列加 `.noted` 标记（下划线/底色，不遮挡文本）；底部：备注 chips 列表（`0x起始–0x结束 · 文本摘要`，摘要超长截断）；点击 chip 选中该 `ByteRange` 并滚动居中；备注按 `pktId + source` 分组显示（换来源不串） |
| 隐私与日志 | 备注文本只存 `INoteStore`，不写日志/诊断包/崩溃报告；`BIN-1004` 仅记 `packetId/source/offset/length`；`DecryptedAppLayer` 来源上的备注导出随明文二次确认 |
| 并发与变更 | 备注新增/删除发布 `IAppEventBus.NoteChanged`，查看器增量刷新 chips 与行内标记，不重载窗口；其它窗口/详情页的同一备注同步更新 |

### 24.3 平台差异汇总（上下文菜单 + 字节查看器）

| 平台 | 菜单触发 | 菜单组件 / 外观 | 字节查看器形态 | 字体 / 每行字节 | 快捷键与输入 |
|---|---|---|---|---|---|
| Windows | 右键、`Apps` 键、`Shift+F10`、平板长按 | `MenuFlyout`（Fluent）：圆角 8、项高 28–30、快捷键右对齐、分隔线按 Section | 模态对话框 720×540（可记忆尺寸），四栏（行号/偏移/Hex/文本）+ 两行吸顶表头 | Cascadia Mono 12 px；16 字节/行（可 8/16/32） | `Ctrl+Shift+B` 打开；`←→` 选字节；`Shift+←→` 扩选；`Ctrl+F` 查找；`F3`/`Shift+F3` 上一下；`Esc` 逐层关闭 |
| Linux | 右键、`F10`、触屏长按 | Adwaita popover：圆角 12、项高 32–34、1 px 描边、焦点环 2 px | 对话框或侧栏面板（与详情联动） | DejaVu Sans Mono 12 px；16 字节/行 | 同上；`F10` 激活菜单栏；`Ctrl+F` 查找 |
| macOS | 右键、`Ctrl+Click`、双指轻点、`Ctrl+F2` | vibrancy 材质菜单：圆角 6、项高 24、主项无图标、`⌘⇧B` 符号快捷键 | 独立面板/窗口（可拖出为标签页） | SF Mono 12 px；16 字节/行 | `⌘⇧B` 打开；`⌘F` 查找；菜单键 `Ctrl+F2`；`Esc` 逐层关闭面板 |
| Android | 长按 500 ms；外接鼠标右键（`PopupMenu`） | `ModalBottomSheet` 动作表：顶部圆角 28、拖拽条、标题、项高 56、危险项 `error` 色 | 全屏 Sheet/页面：头部返回 + 来源胶囊 + 底部选区动作条；选项收进底部表；查找条在表头上方 | Roboto Mono 11 px；默认 8 字节/行；可横滚看文本列 | 返回手势先关查找条再关查看器；长按拖动按字节扩选（或点起点→点终点）；查找/备注按钮触控 ≥ 48 dp；触觉轻反馈 |
| iOS | 长按 500 ms；`⋯` 按钮 | `.contextMenu`：预览卡片 + 圆角 12 模糊菜单、项高 44、destructive 红色 | 全屏 Sheet：大标题 + 分段来源 + 8 字节/行；文本列以行内副行展示；查找条吸顶 | SF Mono 11 px；默认 8 字节/行 | 触觉 `impactMedium`；下拉关闭；VoiceOver 读选区偏移/长度/文本预览与查找计数 |
| HarmonyOS | 长按 500 ms；`⋯` 按钮 | `bindContextMenu` 响应式菜单（预览 + 列表）或半模态：圆角 16、项高 48 vp | 全屏/半模态页面：胶囊来源选择 + 8 字节/行 + 底部动作；查找条与备注 chips 在表头上方/下方 | HarmonyOS Sans 等宽 11 px；默认 8 字节/行 | 返回手势逐层关闭；长按菜单含“查看二进制与文本”“复制 Hex”“复制文本”“查找”“添加备注” |

### 24.4 事件码、失败策略与验收

**（1）新增事件码（`CTX-*` / `BIN-*`，字段均为元数据、不含载荷）**

| 事件码 | 级别 | 触发 | 结构化字段（节选） | 说明 |
|---|---|---|---|---|
| `CTX-1001` | Debug（采样 1/50） | 菜单打开成功 | `targetKind`, `targetId`, `trigger`, `itemCount`, `pluginItemCount`, `degraded`, `elapsedMs` | 高频，采样落盘 |
| `CTX-1002` | Info | 菜单命令执行完成 | `commandId`, `owner`, `targetKind`, `targetId`, `effectKind`, `success`, `elapsedMs` | 行为审计（不含内容；复制内容不落日志） |
| `CTX-1003` | Debug（采样 1/20） | 构建超预算（核心 > 5 ms 或插件 > 20 ms） | `elapsedMs`, `coreMs`, `pluginMs`, `truncatedCount` | 性能回归信号 |
| `CTX-2001` | Warn（聚合） | 插件 provider 抛异常 / 超时 / 与核心 `CommandId` 冲突 | `providerId`, `reason`, `elapsedMs` | 跳过该 provider，菜单 `Degraded=true` |
| `CTX-2002` | Warn | 插件命令执行失败 / 超时 | `commandId`, `pluginId`, `errorKind`, `elapsedMs` | 只影响该项，toast 原因 |
| `CTX-3001` | Warn | 未知命令 / 执行时权限不足 / 目标已失效 | `commandId`, `reason`（`UnknownCommand`/`Permission`/`StaleTarget`/`Unsupported`） | 拒绝执行，无副作用 |
| `BIN-1001` | Debug（采样 1/50） | 打开字节视图 / 读取窗口 | `packetId`, `source`, `offset`, `length`, `totalLength` | 仅元数据 |
| `BIN-1002` | Debug（采样 1/50） | 复制 / 导出字节 | `packetId`, `source`, `format`, `selectionLength`, `revealedDecrypted` | 不含内容 |
| `BIN-1003`（v2.9.1） | Debug（采样 1/50） | 字节/文本查找执行 | `packetId`, `source`, `mode`（`Auto/Hex/Text`）, `hitCount`, `truncated`, `elapsedMs` | **不记查询原文与命中内容**（可能含明文片段） |
| `BIN-1004`（v2.9.1） | Info | 选区备注添加 | `packetId`, `source`, `offset`, `length` | **不记备注文本**；备注内容只存 `INoteStore` |
| `BIN-1005`（v3.35） | Info | 选区备注删除 | `noteId`, `packetId`, `source` | 失败走 `STO-2005`；成功即发 `PacketNoteChanged` |
| `BIN-2001` | Debug（采样 1/20） | 文本编码回退 | `requested`, `effective`, `windowOffset` | UTF-8 严格校验失败回退 Latin-1 |
| `BIN-2002` | Warn | 窗口读取失败（重试 1 次后） | `packetId`, `source`, `errorKind` | 返回 `Result` 失败 + 空态提示 |
| `BIN-2003` | Info | 来源不可用 | `packetId`, `source`, `reason`（`NoKey`/`NotDecrypted`/`NotReassembled`/`PrivacyOff`/`NoRawBytes`） | 正常业务态，不是错误 |
| `BIN-3001` | Error | 偏移越界 / 未对齐 / 内部断言失败 | `packetId`, `source`, `offset`, `length`, `totalLength` | 夹紧/对齐后继续，记内部错误 |

**（2）失败与降级（与 §11.5 对齐）**

| 场景 | 行为 | 用户呈现 |
|---|---|---|
| 插件 provider 异常/超时 | 仅跳过该 provider；`Degraded=true`；`CTX-2001` 聚合 Warn | 菜单其余项正常；诊断面板可见计数 |
| 菜单命令执行失败/无权/目标失效 | 返回 `Result` 失败；`CTX-3001`/`CTX-2002`；不半执行 | toast 显示原因（按 `DisabledReason`/`ErrorInfo.Hint`） |
| 核心菜单构建超预算 | 核心项必出；插件项截断为前 6 项；`Degraded=true` | 无感（仅诊断） |
| 字节来源不可用 | `Unavailable=true` + `UnavailableReason`；`BIN-2003` Info | 空态：“未开启明文显示 / 未加载解密密钥 / 仅已重组流可查看” + 快捷入口（去开启/加载） |
| 窗口读取失败 | 重试 1 次 → 失败返回 `Result` 错误；`BIN-2002` Warn | 查看器内错误条 + 重试按钮；不崩溃、不关闭会话 |
| UTF-8 校验失败 | 回退 Latin-1，`EncodingFallback=true`；`BIN-2001` Debug | 文本列旁标注“编码回退：Latin-1” |
| 偏移越界/未对齐 | 服务夹紧到 `[0, TotalLength)` 并对齐行边界；`BIN-3001` 仅内部错误 | 正常窗口（无感）；不抛异常到 UI |
| 查找无命中 / 非法 Hex 查询（v2.9.1） | 无命中返回空 `Hits`（非错误，`BIN-1003` 记 `hitCount=0`）；非法 Hex 返回 `Result` 校验失败，不抛异常、不改选区 | 查找条显示 `0 结果` 或行内错误原因（如“Hex 查询需为偶数位十六进制”）；输入框内容保留供修改 |
| 选区备注保存失败（v2.9.1） | `ManagePacketNotesUseCase` 返回失败（存储只读/空间不足）；保留 `NoteDraft` 与输入文本，不清空选区 | 备注编辑条保持打开 + toast 原因；可重试或取消 |

**（3）验收清单（v2.9 / v2.9.1）**

1. 四种触发（右键 / 长按 / 键盘菜单键 / `⋯`）在六端都得到同一目标下**同一组 `CommandId`**（平台只影响外观与快捷键显示）。
2. 菜单 `Disabled` 项必带 `DisabledReason`；核心项 ≤ 24、单插件 ≤ 6、子菜单 ≤ 1 层；插件项不出现脚本/URL/HTML，`Danger` 分区无插件项。
3. 执行菜单命令时重新校验权限/能力/目标（不信任 UI `Enabled`）；未知/无权命令返回 `CTX-3001` 且无副作用。
4. 菜单键盘导航（↑↓ Home End Enter Esc、首字母）与读屏语义通过；关闭后焦点回到触发行/选区；右键未选中行会先选中该行。
5. 菜单命令全部路由到既有应用用例（`ManagePacketNotesUseCase` / `QueryPacketKnowledgeUseCase` / `AnalyzeTrafficUseCase` / `ModifyTrafficUseCase` / `ExportDataUseCase` / `ApplyFilterUseCase` / `FollowStreamUseCase`），应用层无新增业务分支。
6. 同一包可在可用 `ByteViewSource` 间切换；不可用来源返回明确原因；未开启明文时不显示解密内容（`RevealDecrypted=false` 默认）。
7. Hex 与文本严格共享字节坐标：点击/扩选双向映射正确（含 UTF-8 多字节整字 → 2–4 字节）；换源/换行宽清空选区。
8. 大包（≥ 1 MB）首次打开 P95 ≤ 30 ms、翻页 ≤ 15 ms、不整包读取；移动端默认 8 字节/行无横向滚动；行虚拟化仅渲染可见行。
9. 文本编码 `Auto` 在非法 UTF-8 时回退 Latin-1 并显示回退标记；`·` 映射统一；文本列 16 列与 16 字节一一对齐。
10. 复制 Hex（带/不带偏移）/文本/C 数组/Base64 与查看器内容一致；`.bin` 导出走 `ExportDataUseCase` 且含明文时二次确认。
11. 协议分区色带来自已有字段偏移（不重复解析）；悬停提示偏移/分区/标签；分区令牌 `region*` 在 `design/tokens/platform-tokens.json` 六端亮暗齐全。
12. 已解密明文不进入日志/诊断包/崩溃报告；`CTX-*`/`BIN-*` 审计日志仅含元数据；原型 `docs/ui-prototype/netlens-ui-platforms.html` 覆盖六端右键/长按菜单与字节查看器并通过无头浏览器截图核对。
13. **字节排版与表头**：Hex 区每字节固定 2 位十六进制 + 1 个空格（`45 00 04 B6`），8B 分组处 2 个空格，末字节后无尾随空格；三列列头始终显示且吸顶，文本列头显示 `文本（ASCII/UTF-8）`（回退时为 `文本（回退：Latin-1）`）；移动端文本副行/浮层也带 `文本` 标签；`SpaceBetweenBytes=false` 紧凑模式仅复制/极窄屏使用并在列头标注。
14. **行号与字节序号标尺（v2.9.1）**：每行行号从 1 连续显示，`LineNumber = floor(Offset / BytesPerRow) + 1`；Hex 列上方第二行吸顶表头显示 `00 01 … 0F` 字节序号标尺，与 Hex 字节逐列对齐（8B 分组处同位置加间隙）；切 8/16/32 字节每行后标尺与行号立即重排；移动端 8 字节/行显示 `00…07` 且对齐；`ShowLineNumbers=false` 时行号列与列头隐藏。
15. **查找（v2.9.1）**：`Ctrl/⌘+F` 或工具栏打开查找条并聚焦；`自动/Hex/文本` 三模式解析正确（`自动` 含空格/`0x`/≥4 位偶数十六进制按 Hex，否则 UTF-8 文本；非法 Hex 给出行内错误不抛异常）；显示 `n/m` 计数，`Enter`/`Shift+Enter`/`F3`/`Shift+F3`/`↑`/`↓` 循环导航并自动选中、滚动居中；Hex 与文本两列命中/当前命中同步高亮，UTF-8 多字节文本命中覆盖整字；命中上限 500 并标截断；只对当前来源窗口匹配、不修改字节；`Esc` 先关查找条再关查看器；查询原文与命中内容不进入日志。
16. **选区备注与联动（v2.9.1）**：从 Hex 选区与文本选区（含 UTF-8 多字节整字）添加的备注写入同一 `NoteAnchor(ByteRange, PacketId, Offset, Length)`；备注 chips 显示偏移区间与摘要，点击选中对应字节并滚动定位；行内 `.noted` 标记在 Hex 与文本两列同步；状态条显示选区对应文本 `文本「…」`（≤20 字符，超长 `…`）；备注文本不进入日志（`BIN-1004` 仅元数据）；切换来源按 `pktId+source` 过滤备注并重算查找结果。

---

## 26. 参考 Fatbeans Creater 的界面信息架构与工作台面板（`v3.0` 新增）

> 参考对象：**Fatbeans Creater（肥豆创客）V1.0.9 全能模式**。2026-12-18 在本机安装目录 `D:\FatbeansCreater` 做**只读**界面编目（UIA 树 + 截图）：主工具栏、封包列表与筛选、18 个右侧面板、菜单、捕获/代理/二级代理/关于对话框、状态栏。本文只借鉴其**交互与信息架构**，不复制会员/登录/支付/商业分发逻辑（NetLens 仍为 MIT，§22）。
>
> 结论：NetLens 内核/模块/服务已覆盖其大部分底层能力（断点、改包、发送、规则、编解码、MCP、代理、更新）；缺口集中在 **① 工作台面板注册与编排**、**② 规则面板的持久化与按钮闭环**、**③ 本地 API/WebHook/转发器宿主**、**④ 工具箱**。本版按最小改动补齐：新增内核 `Workspaces` 契约、M21 Automation、M22 Toolbox、`NetLens.Api`，其余全部复用既有契约，**不新增第三方依赖**。

### 26.1 能力对标总表（Fatbeans → NetLens）

| Fatbeans 界面/能力 | Fatbeans 可见行为（编目） | NetLens 既有归属 | 本版处置 |
|---|---|---|---|
| 主工具栏 | 选择模式 / 配置(F4) / 目标进程 / 启动(F5) / 挂机 / 停止(F6) / 重新开始(F7) / 清空 / HTTP断点 / 捕获数量 / 工具箱 | UI + `CaptureService` + `IBreakpointController` | 新增 `WorkspaceCommandCatalog`（F246）；挂机=暂停写入，重新开始=清空并重启采集（明确二次确认） |
| 封包列表 | 列：序号/备注/时间/进程/协议/方法/访问地址/数据长度；页签：封包列表 / 批量解码 | `PacketListViewModel` + `PacketNote` + `Flows` | 新增 `PacketListProjectionService`（F247）与批量解码（F249） |
| 筛选栏（上/下） | 方向、协议、方法、状态、内容/进程/HTTP 快速筛选 | M07 Filtering | 快捷筛选编译为 `ICompiledFilter`（F248） |
| 封包面板 | 页签：字节流 / 解析/解密 / 文本 / Xml / Json；HEX 视图/注释视图；搜索文本/字节 | §24 二进制/文本查看 + Codecs | 新增 `PacketPresentationService` 五页签投影（F250） |
| 拦截器 | 规则（规则名/拦截条件/放行条件/启用）+ 全选/启停/导入导出；F5 后生效 | `IBreakpointController` + `InterceptQueue`（v2.3 UI 已有 VM） | 新增 `InterceptRuleEngine` + 面板（F251/F252） |
| 修改器 | 规则（规则名/规则/启用/序号），通用 + HTTP 规则 | `ModificationEngine`（§13） | 规则持久化 `ModifierRuleStore`（F253） |
| 发送器 | 方案、TCP/UDP/WS 页签、列表/逐个循环、次数、间隔随机、F8 发送/F9 停止 | `IPacketSender`（§13） | `SenderSchemeStore` + `ComposerService`（F254） |
| HTTP 发送器 | 方案、方法/URL/头/体、循环与间隔、开始/停止 | `IPacketSender` + Proxy | `HttpRequestComposer`（F255） |
| 回复器 | 命中内容自动回发；启用/停用/导入导出 | Rules 管线 | `ResponderEngine` + `AutoResponderStage`（F256） |
| 取值器 | 简单值 / 从封包取值 / 表达式 / 合并；最后一次取值结果 | Rules 变量能力 | `ValueLibrary` + 白名单表达式（F257） |
| 重定向 | TCP/HTTP 规则（原地址 → 重定向至） | Tunnel / Rules | `RedirectRuleEngine` + `RedirectStage`（F258） |
| 数据流量 | 折线图 + 周期选择 + 按进程/按 IP 端口统计 | Flows | `TrafficStatsService`（F259） |
| 封包比对 | 添加数据/保存/清空/隐藏无差异行 | `Algorithms.Diff`（v2.4） | `PacketCompareService`（F260） |
| 工具箱 | 9 个页签：编码/进制/压缩/加密/文件搜索/提取/时间戳/正则/随机密码 | 无 | 新增 M22 Toolbox（F261–F263） |
| 解码器 | 插件列表（名称/类型/作者/版本/描述）+ 测试区（解码>> / <<编码） | M09 Codecs | `DecoderCatalogService` + 面板（F264） |
| 日志 | 只读等宽日志流 | §11 LogPipeline | `LogPanelViewModel`（F265） |
| API | 启动/停止、端口、帮助文档、接口目录 | `NetLens.WebConsole` 宿主能力 | 新增 `NetLens.Api`（F266/F267） |
| WebHook | 启动/停止、接口地址、示例代码；开启后内置规则全部让位 | Rules | M21 `WebHookDispatcher` + `AutomationGate`（F268/F270） |
| 转发器 | 启用/停止、并发数、队列上限、目标地址、测试、规则表 | Rules | M21 `ForwarderDispatcher`（F269） |
| AI-MCP | 启动/停止、mcp.json 示例、功能介绍 | `NetLens.Mcp` | `McpPanelViewModel`（F272） |
| 桌面（欢迎页） | 近期打开、视频教学、QQ 群 | 无 | `HomeViewModel`（F273，仅本地近期会话，无外部推广） |
| 全局菜单 | 文件（导入 pcap/saz/har/chlsj；导出 14 种格式）、编辑（复制多种编码）、代理、证书、插件、视图、帮助 | `ImportSessionUseCase`/`ExportDataUseCase`/Proxy/Platform | `WorkspaceMenuCatalog`（F274）；**导出格式按许可证与实现能力裁剪**（§22） |

### 26.2 主窗口信息架构（区域 · 尺寸 · 状态）

| 区域 | 桌面（≥960 dp） | 移动（<600 dp） | 归属 | 说明 |
|---|---|---|---|---|
| 标题栏 | 38–44 dp；应用名 + 会话/抓包状态 + 窗口按钮 | 大标题/顶栏 + 状态卡 | UI 外壳 | 只显示会话名与采集状态，会话动作在会话条（§27.1 L4）；改名走 `RenameSessionUseCase` |
| 会话条 | 31 dp：会话名 + 状态 + 开始时间/包数/体积 + 切换/新建/保存/导出 | 工具页顶部「会话 · 名称」+ 会话管理入口 | `SessionBarViewModel` | v3.1 新增（F277）；移动端动作收敛到会话管理页 |
| 左侧栏 | 236 dp：品牌 + 3 页导航 + 19 面板分组导航 + 会话管理/配置中心 + 页脚 | 底部 Tabbar + 工具页 | `PanelDockViewModel` | v3.1 新增分组导航（§27.1 L1）；底部两项常驻（L5） |
| 顶部菜单 | 「菜单」按钮 → 分组下拉（文件/编辑/代理/证书/视图/帮助） | 溢出菜单 | `WorkspaceMenuCatalog` | 菜单项等价于面板/用例命令，不重复实现逻辑 |
| 主工具栏 | 44 dp：启动/停止、重新开始、清空、配置、断点、捕获数量、工具箱 | 状态卡按钮 + FAB | `WorkspaceShellViewModel` | 捕获中「启动」禁用、「停止」启用；断点显示枚举态 |
| 目标条 | 46 dp：应用 chips（含子进程开关/归属统计/警告）+ 过滤入口；右侧「选择应用…」「归属诊断」入口 | 应用 chips 横滑 | `CaptureTargetsBarViewModel`（§21，v3.54 落地；v3.55 目标选择器；v3.56 启动前多选；v3.57 归属诊断入口） | 抓包中 chips 为当前范围：× 移除、`+ 应用` 追加、`含子进程` 开关、`选择应用…`（打开 `AppPickerDialog` 整体替换目标集合），均经用例热更新；未抓包时为运行中应用选择 + `选择应用…`（v3.56：确认后保存为待启动范围，开始抓包下发多目标 / 排除项 / 含子进程）；「归属诊断」chip（`OpenAttributionDiagnosticsCommand`）打开或刷新诊断页 |
| 筛选栏 | 30 dp：方向/协议/方法/状态 chips + 快捷筛选 + 清空 | 分段控件 + 筛选 Sheet | `PacketListFilterViewModel` | 筛选只影响显示，不丢包、不改序号 |
| 列表页签 | 28 dp：`封包列表` / `批量解码` | 顶部分段 | `PacketListViewModel` | 批量解码显示勾选包的解码结果 |
| 包表格 | 行高 30 dp；列 8 列（可按能力隐藏） | 卡片列表 | `PacketListViewModel` | 默认按 `Sequence` 排序；迟到包标注不重排 |
| 右侧功能坞 | 320 dp；标题（面板名 + 分组标签）+ 内容 + 页脚；可收起 | 工具页 → 全屏面板 | `PanelDockViewModel` | 19 面板见 §26.4；切换控件只在左栏（§27.1 L1/L2）；移动端子集见 §26.3 |
| 状态栏 | 28 dp：计数 + 服务开关 + 选中字节 | 底部 Tab / 状态卡 | `WorkspaceShellViewModel` | 服务开关点击即启停（二次确认） |

**布局状态**：面板显隐、宽度、激活面板、列表列宽/排序、筛选条件、窗口位置 → `WorkspaceLayoutState`（单一事实源，§26.8）；恢复失败回退默认布局并记 `WKS-2001`。

### 26.3 面板注册、布局与能力门控（`NetLens.Kernel.Workspaces`）

```csharp
namespace NetLens.Kernel.Workspaces;

public enum WorkspacePanelGroup { Inspect, Modify, Send, Analyze, Tool, Service, System }
public enum WorkspacePanelPlacement { Dock, Primary, ToolWindow, MobileSheet }
public enum WorkspacePanelAvailability { Available, RequiresSelection, RequiresCapability, RequiresModule, Hidden }

public sealed record WorkspacePanelDescriptor(
    string Id, string Title, string IconKey, int Order,
    WorkspacePanelGroup Group,
    string? ModuleId,                 // 触发懒加载的模块（null = 内核/UI 自带）
    string? RequiredCapability,       // RuntimeCapabilities 键（如 "breakpoint"、"webhook"）
    WorkspacePanelPlacement Placement,
    bool MobileAvailable,
    bool Closeable = true,
    int DefaultWidth = 320);

public sealed record WorkspaceLayoutState(
    IReadOnlyList<string> VisiblePanelIds,
    string ActivePanelId,
    IReadOnlyDictionary<string, int> PanelWidths,
    IReadOnlyDictionary<string, bool> CollapsedGroups,
    string? FilterPresetId,
    int SchemaVersion);

public interface IWorkspacePanelRegistry
{
    IReadOnlyList<WorkspacePanelDescriptor> All { get; }   // 显式注册，无反射
    WorkspacePanelDescriptor? Find(string id);
    WorkspacePanelAvailability Resolve(string id, RuntimeCapabilities caps, bool hasSelection);
}

public interface IWorkspacePanelStateStore
{
    ValueTask<WorkspaceLayoutState> LoadAsync(CancellationToken ct);
    ValueTask SaveAsync(WorkspaceLayoutState state, CancellationToken ct);  // 去抖 500ms，原子写
}
```

| # | 规则 | 说明 |
|---|---|---|
| W1 | 面板清单**显式注册**（组合根 `AddWorkspacePanels`），禁止反射扫描 | AOT 安全；顺序与分组稳定 |
| W2 | 面板不作为安全边界 | 可用性仅为展示；执行时用例重新校验能力/权限/目标（与 §24 R4 一致） |
| W3 | 打开面板才触发模块加载 | `ModuleLoadTrigger.PanelOpened`；模块缺失显示“未安装/可下载”，不抛异常 |
| W4 | 面板不直接引用 `Modules.*` 实现 | 只绑定服务/应用视图模型；模块经契约注入 |
| W5 | 移动端子集由 `MobileAvailable` 决定 | 发送/HTTP发送器/转发器/解码器在移动端只读或隐藏（无本机发送通道时） |
| W6 | 面板内容必须有三态 | loading / empty（带下一步动作）/ error（带原因与重试） |
| W7 | 激活面板切换 P95 ≤ 50 ms（已加载模块） | 懒加载首次 ≤ 400 ms，先显示骨架 |
| W8 | 布局持久化失败不阻塞启动 | 回退默认布局，`WKS-2001` Warn |

**落地现状（`v3.43`，Kernel 契约 + 面板工作台）**：面板注册、能力门控与布局持久化已上收到 `NetLens.Kernel.Workspaces`，界面层只做渲染与门控展示。**面板落地（`v3.65`）**：22 面板全部为真实内容（详情 / 封包 / 主页 / 流量统计 / 封包比对 / 日志 / 工具箱 / 解码器 / 取值器 / 发送器 / HTTP 发送器 + 拦截 / 修改 / 回复 / 重定向 4 个规则面板 + `api` / `mcp` / `update` / `ai` + `webhook` / `forwarder`）。

| 层 | 现状 | 说明 |
|---|---|---|
| 内核契约 | `NetLens.Kernel.Workspaces`：`IWorkspacePanelRegistry` + `WorkspacePanelRegistry`（显式注册 22 面板，按分组 → 顺序 → Id 排序）、`WorkspaceLayoutState` / `WorkspaceLayoutDefaults`、`WorkspaceCapabilitySnapshot`、`IWorkspacePanelStateStore` + `JsonWorkspacePanelStateStore`（`config/workspace.json`，去抖 500ms、原子写、坏文件备份 `.bad` + `WKS-2001`）+ `InMemoryWorkspacePanelStateStore`、`WorkspaceLayoutService`（`DockWidth` / `ActivePanelId` / `FilterPresetId` / `Track` / 显隐 / 分组折叠 / `FlushAsync` / `Changed`） | 门控顺序：`NeedsSelection` → `ModuleId` → `RequiredCapability`；`Resolve` 仅用于展示，执行时用例仍重新校验（W2） |
| 注册 | `WorkspacePanelCatalog`（7 组 21 个描述符：检查 2 / 改写 4 / 发送 2 / 分析 3 / 工具 2 / 服务 4 / 系统 4）经 `ToUiPanel` + `IPanelService`（§30.3）显式注册；各工作台页仍在构造期**显式注册** | 应用 / Web 工作台各 5 个：请求列表 · 会话 · 统计分析 · 改写 · 详情坞，Id 形如 `workbench.app.req` / `workbench.web.dock`，Region 为「应用工作台 / Web 工作台」；`UiPanelDescriptor` 已扩 `Group` / `Order` / `ModuleId` / `RequiredCapability` / `Placement` / `MobileAvailable` / `Closeable` / `DefaultWidth` / `NeedsSelection` |
| 编排 | `TxnWorkbenchPage.ApplyPanelLayout`（订阅 `Changed`）：页签显隐、详情坞 `IsVisible` + 列宽 274→0（`v3.33` 起坞前插 `Ui.DockSplitter()`，显隐随之同步；`v3.37` 起该分隔条为自绘 `DockSplitterBar`，10 px 命中区、拖动或 `←/→` 调右邻坞列宽；`v3.40` 起列宽取自 `UiLayout.DockWidth`（落盘记忆），显隐不再重置回默认 274；`v3.41` 起面板显隐本身也落盘（`ui-layout.json` 的 `panel.<id>`，注册时按记忆恢复））、隐藏当前视图时切到第一个可见视图 | 隐藏全部视图时兜底回「请求列表」，页签至少可点 |
| 面板工作台 | `PanelWorkbenchPage` + `PanelWorkbenchViewModel`（`ShellPage.Panels`，侧栏「面板工作台」）：左栏 7 组折叠（`CollapsedGroups`）与显隐记忆，右栏三态（loading / empty / error），激活面板与分组折叠写 `config/workspace.json` | 面板切换写 `WKS-1001`（Debug），不可用写 `WKS-2002`（Warn）；`detail` / `packet` 复用 `DetailDock` + 封包选择器；`home` / `stats` / `compare` / `log` / `toolbox` / `decoder`（v3.44） / `values`（v3.44）为真实内容，`intercept` / `modifier` / `responder` / `redirect`（v3.48 壳、v3.60 接真实规则存储）为规则面板，`composer` / `http-composer`（v3.61）为真实发送，`api` / `mcp` / `update`（v3.63）为真实服务控制与状态，`ai`（v3.64）为 AI Provider 设置，`webhook` / `forwarder`（v3.65）为 WebHook / 转发器真实控制与规则管理 |
| 操作入口 | 配置中心「工作台面板」分区（按 Region 分组芯片开关，芯片容器 `WrapPanel` 换行）+ 面板工作台左栏点击激活 | 关掉某 Region 最后一个可见面板时拒绝并提示 `UI-2001`（每个工作台至少一个面板）；工作台面板可全部隐藏并在右栏提示到配置中心重新勾选 |
| 未做 | 移动端面板布局与 `MobileAvailable` 子集渲染；布局跨设备同步；WebHook 规则匹配引擎（`WebHookRuleEngine` / 抓包管线挂钩）与转发器抓包管线自动入队（面板已支持手动入队 / 测试与规则管理） | 能力键未接线时 `Resolve` 返回 `RequiresCapability`；`decoder` / `values` 两个键已在 v3.44 接线（`WorkspacePanelCatalog.Features`）；`WorkspaceLayoutService` 的布局落盘为 `config/workspace.json`，`UiLayout` 的 `ui-layout.json` 仅保留页签面板开关兼容 |

### 26.3.1 面板承载面：功能坞 vs 弹窗（`v3.138`，原型 v3.23）

> **规则**：内容少的面板放**右侧功能坞**（`dock`）；内容多、结构复杂的面板用**模态弹窗**（`dialog`）承载，便于查看与修改。承载面分类是契约（`panels.md`「承载面」列 / `manifest.json` 的 `panels[].surface`），具体承载控件由客户端决定。

**判定维度**（命中任一 → 弹窗）：

| # | 维度 | 例子 |
|---|---|---|
| 1 | 多行文本 / 代码 / 请求体编辑，或大段输出 | 发送器 `composer` / HTTP 发送器 `http` / 修改器 `modifier` / 转发器 `forwarder` |
| 2 | 面板内部有多个页签 / 子视图 | 封包 `packet`（五页签）/ 工具箱 `toolbox` / 解码器 `decoder` |
| 3 | 列表 + 详细编辑 / 发送 / 测试的复合操作 | 拦截器 `intercept` / 回复器 `responder` / Mock 服务器 `mockserver` / 发送方案 `scheme` |
| 4 | 并排对照（双栏 diff / 两路数据） | 封包比对 `compare` / 请求比对 `webcompare` / 追踪流 `follow` |
| 5 | 单列表格需要横向滚动（列多） | 集合与环境 `collection` / 批量重放 `replay` / 代码生成 `codegen` |

**清单**（原型 63 面板 = 34 功能坞 + 29 弹窗；按通道，全量见 `panels.md`）：

| 通道 | 功能坞（`dock`） | 弹窗（`dialog`） |
|---|---|---|
| 三通道共用（4 个） | `detail` 详情、`log` 日志 | `packet` 封包、`toolbox` 工具箱 |
| 网卡（专属 19 + 共用 4；功能坞页签 15，可见弹窗 8） | 专属 13：`protocols` 协议分层、`endpoints` 端点统计、`conv` 会话与流、`resolve` 名称解析、`expert` 专家信息、`iograph` 吞吐与 IO、`protodist` 协议分布、`dedup` 去重与标注、`geo` 地址与地理库、`nicca` 证书与解密、`pcap` 存储与导出、`pcapfile` 文件与命令行、`lua` 插件与脚本 | 专属 6：`follow` 追踪流、`editpkt` 编辑封包、`composer` 构造发送、`replay` 批量重放、`nic` 网卡与过滤器、`decoder` 解码器 |
| 应用（专属 21 + 共用 4；功能坞页签 13，可见弹窗 12） | 专属 11：`applist` 应用与进程、`listfilter` 列表过滤、`appstats` 应用流量、`appexpert` 专家信息、`apptime` 时序与耗时、`proxy2` 二级代理、`webhook`、`mcp`、`api`、`codec` 编解码插件、`publish` 打包与授权 | 专属 10：`values` 取值器、`compare` 封包比对、`intercept` 拦截器、`modifier` 修改器、`responder` 回复器、`redirect` 重定向、`appsend` 封包发送、`http` HTTP 发送器、`scheme` 发送方案、`forwarder` 转发器 |
| Web（专属 19 + 共用 4；功能坞页签 10，可见弹窗 13） | 专属 8：`websess` 会话分类、`webfilter` 过滤器、`webws` WS / SSE 流、`waterfall` 时间线与瀑布、`webstats` 状态与耗时、`upstream` 上游与代理、`webca` 证书与 HTTPS、`webexport` 导入导出 | 专属 11：`webcompare` 请求比对、`webvalues` 取值器、`webbreak` 断点、`webrewrite` 重写规则、`webmock` Mock 回复、`webrdr` 重定向、`webhttp` HTTP 发送/API 测试、`collection` 集合与环境、`mockserver` Mock 服务器、`webforward` 转发器、`codegen` 代码生成 |

> 说明：「功能坞页签」= 共用 2（`detail` / `log`）+ 通道专属轻量面板；「可见弹窗」= 共用 2（`packet` / `toolbox`）+ 通道专属弹窗面板（三通道合计 63 = 34 功能坞 + 29 弹窗）。

> 说明：`nic`（面板）是网卡通道的「网卡与过滤器」演示面板，与固定对话框 `DLG-NIC`（`data-dialog="nic"`）不是同一对象；「客户端 23 个注册面板」与「原型 63 个演示面板」的映射见 `panels.md`。

**交互约定**（原型对齐项）：

| 项 | 约定 |
|---|---|
| 统一入口 | 打开面板统一走 `openPanel(id)`：桌面平台且 `surface === 'dialog'` → 模态弹窗（`state.panelDialog`）；否则 → 右侧功能坞（`state.dockPanel` + `state.dockOpen`）。入口动作 `panel`、命令面板 `panel:<id>`、`goto-panel`、深链 `?panel=<id>`、右键（改包 / 追踪流）与快捷键 `flow.follow` 全部经它分流 |
| 工具二级菜单 | 复杂面板项右侧带「弹窗」徽标（`.pm-tag`），`title` 说明「内容较多：以弹窗打开，便于查看与修改」；当前激活（弹窗或功能坞）项高亮 |
| 功能坞页签 | 只列当前通道的轻量面板（`dockPanels()`）；当前 `dockPanel` 指向复杂面板或不可见时回落 `detail` |
| 弹窗结构 | 标题栏（面板图标 + 面板名 + 分组标签 + 「复杂面板 · 弹窗」小标 + 关闭）、体（复用 `renderPanelBody(id)`，隐藏体内 `.dp-title`，`data-scroll="paneldlg"` 记忆滚动）、脚（说明「Esc、点遮罩或『关闭』返回原右侧面板」+「关闭」）；宽 `min(920px, calc(100% - 72px))`、最大高 `calc(100% - 48px)`，≤720 px 视口 `calc(100% - 24px)` |
| 互斥与关闭 | `panelDialog` 与普通对话框 `dialog` 互斥（开弹窗清 `dialog`）；任一弹窗打开时全局快捷键不触发（Esc 除外）；`dialog-close` / Esc 逐层：先关 `dialog` / 改键窗，再关 `panelDialog`；点遮罩关闭 |
| 移动端 | 承载面区分**不生效**：移动端无右侧功能坞与面板弹窗，`mobile:true` 面板一律从工具页以底部全屏 Sheet（`mobilePanel`）打开（§29.7 / W5） |

**客户端落点**：

| 项 | 落点 |
|---|---|
| 承载面字段 | `WorkspacePanelCatalog.cs` 的 `Placement` 参数 → `WorkspacePanelPlacement`（`Dock` / `Primary` / `ToolWindow` / `MobileSheet`，`src/NetLens.Kernel/Workspaces/WorkspacePanel.cs`）；现状 23 个注册面板全部 `Dock` |
| 弹窗宿主 | 复杂面板以对话框窗口 / 工具窗（`ToolWindow`）承载：`PanelWorkbenchPage.cs` / `PanelWorkbenchViewModel.cs` 按 `Placement` 路由；窗口栈与 `IDialogService`（`src/NetLens.UI/Services/UiServiceContracts.cs`，现仅 `ConfirmAsync` / `AlertAsync`）需扩展面板窗口宿主；关闭走窗口命令，不维护 `panelDialog` 字段（`MOCK-12`） |
| 功能坞 | 右侧 Dock 只放轻量面板；工具菜单对复杂面板标「弹窗」并直接打开窗口；`ShellChromeViewModel` / `PanelWorkbenchPage` 的 `OpenPanelInWorkbench` 按 `Placement` 分流（对齐原型 `openPanel` 语义，不抄 state 写法） |
| 移动端 | `MobileAvailable` + `MobileSheet`（与 §26.3 W5 一致），不新增弹窗概念 |
| 验收 | `panels.md` 承载面列与本节判定维度一致；复杂面板不出现在右侧功能坞页签；Esc / 遮罩 / 关闭逐层；移动端无弹窗 |

### 26.3.2 面板内容结构（`v3.139` / `v3.140` / `v3.141`，原型 v3.24 / v3.25 / v3.26）

> **规则**：面板（功能坞或弹窗）都要有可读的内容层次：**先给指标，再给主体，最后给动作**。内容少的声明式面板用「指标条 + 一张表」；内容多且需在多个对象间切换的弹窗面板用「左清单 + 右主体」双栏，让用户在同一面板里选对象、看细节、做修改。

**内容层次**（自上而下，缺项跳过）：

| # | 层 | 作用 | 原型实现 |
|---|---|---|---|
| 1 | 标题 | 面板图标 + 名称 + 分组（弹窗时由弹窗标题栏承担，体内 `.dp-title` 隐藏） | `.dp-title` / `renderPanelDialog` |
| 2 | 指标条 | 2–4 个**能从当前数据算出来**的数字（不带假趋势、不做按钮） | `kpiRow([[标签, 值, 注?], …])` |
| 3 | 说明 | 一句话说明这块数据是什么、口径是什么 | `.dp-hint` |
| 4 | 主内容 | 声明式面板 = 一张表；弹窗面板 = 双栏（左清单 + 右主体） | `.tiny-table` / `dpCols(side, main)` |
| 5 | 注记 | 口径 / 限制 / 风险提示（如「载荷未解出只显示元数据」） | `.note-strip` |
| 6 | 动作 | 复制 / 导出 / 跳关联面板 / 打开对话框；弹窗面板为行内真实操作 | `.dp-actions` / 面板内按钮 |

**内容件**：

| 内容件 | 原型类 / 函数 | 用法约定 | 客户端落点 |
|---|---|---|---|
| 指标条 | `.kpi-row` / `.kpi` / `kpiRow(items)` | 2–4 项，值必须是当前表格 / 数据算出的数字或确定的运行态；查询无结果显示「—」而非 0 | `PanelWorkbenchPage` 各面板顶部指标区（只读文本 / 数值控件） |
| 双栏 | `.dp-cols` / `dpCols(side, main)` | 只用于「多选一」的弹窗面板（左清单 176–236 px、右主体自适应；≤720 px 视口叠单列；左清单最大高 340 px） | 面板视图内两列 `Grid`（移动端单列 / Sheet） |
| 清单项 | `.dp-item(.on)` / `dpItem(on, act, value, title, sub)` | 一行一个对象（主标题 + 副标题），选中态 `.on`；点击切换右主体 | 列表控件 + 选中项 ViewModel 属性 |
| 代码块 | `.code-block > pre` / `.code-head` / `seg` | 等宽只读代码，语言页签用分段控件；示例文本不含 Cookie / Authorization 等凭据 | 只读文本控件 + 复制命令（`IClipboardService`） |
| 字段校验 | `.edit-table` / `.chk-val.ok` / `.chk-val.bad` | 字段行内校验，失败项标红并给出规则；**任一失败禁用提交**，提交时不发送 | `PanelWorkbenchPage` 校验器（与拦截器 / 修改器共用），失败按 `WKS-2002` 级提示 |
| 状态行 | `.send-status(.warn)`（`⚠` 前缀为告警） | 操作结果 / 正常拒绝原因，保留在上一次操作之后（不弹窗打断） | 状态文本绑定 |

**弹窗面板的栏位与动作**（7 个专用内容面板）：

| 面板 | 左栏 | 右主体 | 动作 |
|---|---|---|---|
| 追踪流 `follow` | 流列表（端点 / 协议 / 包数 / 大小；默认选包数最多的流，取前 12 条） | 端点对 + 4 指标（包 / 字节 / 方向 / 时长）+ 双向消息（方向 / 序号 / 时间 / 长度 / 载荷；未解出应用层时标「只显示元数据」） | 选流 `follow-pick`、复制重组 `follow-copy`、查看封包、跳编辑封包 |
| 代码生成 `codegen` | 来源请求列表（方法 + URL，最多 10 条） | 语言页签（curl / Python / JavaScript / Go）+ 4 指标（语言 / 方法 / 来源 / 变量）+ 代码块 | 选请求 `codegen-pick`、切语言 `codegen-lang`、复制 `codegen-copy` |
| 编辑封包 `editpkt` | 目标包（`state.detailId`，含封包选择 / 字节查看入口） | TTL / Window / Payload 三行编辑 + 三项校验结果（TTL 1–255 整数、Window 0–65535 整数、Payload 1–64 字节且同步 Content-Length） | 发送 `edit-send`（任一失败禁用）、恢复默认 `edit-reset` |
| 批量重放 `replay` | 方案列表（循环 / 次数 / 包数） | 4 指标（包 / 循环 / 次数 / 间隔）+ 包清单 + 运行进度条 + 启停 | 选方案 `replay-pick`、开始 `replay-run`、停止 `replay-stop`、保存方案 |
| Mock 服务器 `mockserver` | 监听端口 + 服务开关 + 新增规则 | 4 指标（服务 / 规则 / 启用 / 命中）+ 规则表（名称 / 方法 / 路径 / 响应 / 延迟 / 命中 / 操作），停用规则整行降透明度 | 开关 `mock-svc`、规则启停 `mock-toggle`、新增 `mock-add`、删除 `mock-del`、Mock 回复 / HTTP 发送器入口 |
| 取值器 `values`（`webvalues` 同） | 取值清单（`value-pick`：名称 + 种类 · 类型 · 结果，最多 6 项；空清单给创建提示） | 4 指标（当前结果 / 类型 / 来源 / 清单）+ 来源卡（表达式或偏移来源 + 求值规则）+ 重新求值 / 删除 / 复制 | 选值 `value-pick`、重新求值 `value-eval`、删除 `value-del`、添加表达式 `value-add`、导入导出 `value-io` |
| 解码器 `decoder` | 解码器清单（`decoder-pick`：名称 + 类型 · 版本，8 个） | 4 指标（当前 / 类型 / 版本 / 类别）+ 说明卡（名称 · 类型 + 描述）+ 测试输入 `decTest.input` + 解码 / 编码输出 | 选解码器 `decoder-pick`、解码 `decoder-run`（`data-dir="decode"`）、编码 `decoder-run`（`data-dir="encode"`） |

**声明式面板**（27 个 `PANEL_SPECS` 面板）：每个必须给 `kpis`（2–4 项）与 `acts`（≥1 项）；`acts` 只用三种入口：`ACT_COPY`（复制面板文本）、`ACT_EXPORT(file)`（导出当前表为文本 / CSV）、`ACT_OPEN(id, label)`（跳关联面板或打开固定对话框）。不写 `PANEL_SPECS` 的面板走专用渲染（`PANEL_BODY`），不得留空白壳。

**客户端落点**：

| 项 | 落点 |
|---|---|
| 内容视图 | `PanelWorkbenchPage.cs` 各面板视图按本节层次组织（指标区 → 主体 → 动作区）；指标值来自服务 DTO 聚合，不在 UI 侧造数（`MOCK-01`） |
| 指标数据 | 用已有查询结果计算（包 / 流 / 字节 / 命中 / 规则数等）；查询未返回时显示「—」 |
| 校验与发送 | TTL / Window / Payload 校验放 ViewModel / 领域服务；失败不调用发送用例，状态行给出原因；发送成功后原包保留在会话中（新包追加尾部，对齐 §28 发送链路） |
| 演示数据 | `REPLAY_SCHEMES` / `MOCK_RULES` / `MOCK_CFG` / `EDIT_CFG` 与 `state.followFlow` / `codegenLang` / `codegenSeq` / `replaySel` / `replayRun` 全属 `MOCK-01` / `MOCK-06`（`setTimeout` 模拟进度），客户端以真实服务用例与可取消任务替代 |
| 验收 | 每个声明式面板有 ≥2 个指标与 ≥1 个可用操作；5 个弹窗面板左清单可选、右主体随之变化；校验失败提交按钮禁用；重放进度可取消；Mock 规则可增删启停 |

**内容件补全（`v3.140`，原型 v3.25）**——把同一套内容层次补到其余专用渲染面板，并再扩两个双栏面板：

| 项 | 约定 |
|---|---|
| 全量指标条 | 三通道 63 个面板（可见 71 项）标题下均有 2–4 个指标卡（`kpiRow`），值一律由当前数据即时计算（计数 / 合计 / 极值 / 状态枚举）；不写装饰性趋势、不做按钮；查询无结果写「—」而不是 0 |
| 专用面板指标口径 | 详情（长度 / 方向 / 归属 / 状态）· 封包（长度 / 方向 / 归属）· 数据流量（包 / 总字节 / 峰值桶 / 平均包长）· 规则四件（规则 / 启用 / 停用，拦截器加「待决」）· 发送器（方案包 / 循环 / 已发 / 失败）· HTTP 发送器（方法 / 目标 host / 次数 / 间隔）· 封包比对（未运行：左侧 / 右侧 / 待比对；运行后：差异 / 相同 / 行 / 显示）· 工具箱（当前协议 / 协议族 / 协议工具 / 当前组）· 日志（显示 / 总计 / 警告 / 错误）· 网卡（网卡 / 在线 / 当前 / 快照）· 协议分层（协议 / 包 / 字节 / 应用层）· 端点（端点 / 远端 / 本机 / 总字节）· 专家（条目 / 错误 / 警告 / 提示）· AI-MCP（服务 / 端口 / 协议）· 本地 API（服务 / 端口 / 端点 / 仅回环）· WebHook（服务 / 接管域 / 回调）· 转发器（服务 / 并发 / 队列 / 丢弃）· 编辑封包（目标包 / 字段 / 校验通过 / 状态） |
| 双栏（7 个） | `follow` / `editpkt` / `replay` / `mockserver` / `codegen`（`v3.139`）+ `values` 取值器（左清单 `value-pick`：主标题 + 种类 · 类型 · 结果；右主体：当前结果 / 类型 / 来源 / 清单 4 指标 + 来源卡 + 重新求值 `value-eval` / 删除 `value-del` / 复制）+ `decoder` 解码器（左清单 `decoder-pick`：名称 + 类型 · 版本；右主体：当前 / 类型 / 版本 / 类别 4 指标 + 说明卡 + 测试区 `decTest.input` / `decoder-run`） |
| 来源卡 | `.dp-card`：标题 + 等宽来源（表达式 / 偏移来源 / 解码器描述）+ 口径说明；只读，不放可编辑控件 |
| 选中项维护 | 清单选中态由状态记住（`state.valueSel` / `followFlow` / `codegenSeq` / `replaySel` / `DEC_TEST.id`）；新增项自动选中，删除选中项后回落清单第一项 |
| 复制 / 导出范围 | 弹窗面板内「复制 / 导出面板文本」取弹窗自身内容（`.panel-dlg-body`），不回落到底下的功能坞 |
| 描述层同步 | `tools/ui-spec.js` 抽取动作时一并扫描 `dpItem(on, '<act>', …)` 的第二个参数；`follow-pick` / `codegen-pick` / `replay-pick` / `value-pick` / `decoder-pick` 均在 `actions.md` 的 `panels-content` / `panels-analyze` 域登记 |

验收（`v3.140`）：三通道全部可见面板都有 2–4 个指标卡（`tests/content.check.js` 第 10 节）；取值器 / 解码器左清单可点选、右主体随之变化、新增 / 删除 / 求值 / 编解码方向真实生效（第 11–12 节）；弹窗内复制 / 导出只取弹窗内容；`?panel=<dock 面板>` 展开右侧功能坞。

**易用性增强（`v3.141`，原型 v3.26）**——面板不只要「有内容」，还要「找得到、筛得动、点得顺」：

| 项 | 约定 |
|---|---|
| 双栏清单过滤 | 左清单顶部单行过滤框（`dpFilter(pid, ph)` → `input[data-role="dp-filter"][data-panel]`，值写 `state.dpQuery[pid]`，大小写不敏感，`Esc` 清空、`Enter` 不提交，IME 组合期间不重渲染）；5 个面板：`values`（名称 / 种类 / 类型 / 结果）、`decoder`（名称 / 类型 / 版本 / 描述）、`follow`（域名 / IP / 协议）、`codegen`（方法 / URL / 序号）、`replay`（方案名 / 循环方式，保留原下标作 `data-value`）；有过滤词时 `.dp-count` 显示「匹配 / 总数」，无命中显示空状态 +「清除过滤」`panel-filter-clear`；`value-add` 自动清掉 `values` 过滤词 |
| 空状态 | `dpEmpty(icon, title, hint, action)` / `.dp-empty`：无数据、无匹配、无该类型时给「图标 + 标题 + 原因 + 主操作」，不留空白或单句灰字；主操作按场景：添加表达式（`value-add`）、清除过滤（`panel-filter-clear`）、开始抓包（`capture-start`）、去 Web 抓包（`page` = `web`） |
| 放大到弹窗 | 功能坞标题栏「放大到弹窗」按钮 `panel-expand`（`expand` 图标）：把当前轻量面板以模态弹窗打开（复用同一 `renderPanelBody`，更宽）；`dockPanel` 指向复杂面板时回落 `detail`；弹窗标识「功能坞面板 · 放大查看」/「复杂面板 · 弹窗」，关闭（Esc / 遮罩 / 关闭）回到原功能坞面板 |
| 相关面板 | 面板底部 `.dp-related` 行（`PANEL_RELATED` + `relatedPanels(id)`）：每面板 2–3 个同通道或三通道共用候选，按当前通道可见性裁剪、去自身；桌面走 `panel` 分流（复杂面板开弹窗），移动端只列 `mobile` 面板并走 `mobile-panel` |
| 表单实时校验 | HTTP 发送器 `panelHttp` 复用 `parseHttpInputs` 渲染 `data-role="http-check"`：通过显示「✓ 校验通过：方法 URL（次数 / 间隔）」；非法显示「⚠ 原因」并禁用 `http-send`（与处理器同一套规则与文案） |
| 键盘与细节 | 双栏清单项焦点下 `↑` / `↓` 切换并选中（`render()` 重渲染后焦点跟随 `.dp-item.on`）；长表格表头在 `.dock-body` / `.panel-dlg-body` 内 `position: sticky; top: 0` 吸顶；`.send-status.ok` 通过色；`.dock-head` 双图标按钮间距收紧 |
| 描述层同步 | `tools/ui-spec.js` 的 `panels-content` 域登记 `panel-expand` / `panel-filter-clear`（动作 229 → 231）；`global.md` §7 面板内容件补「过滤框」「空状态」「相关面板」「放大查看」四行 |

验收（`v3.141`）：5 个双栏面板过滤后清单收敛且计数为「匹配 / 总数」、无命中出空状态且「清除过滤」可恢复（`tests/content.check.js` 第 13 节）；拦截队列为空 / 发送器方案为空 / 端点无该类型 / 专家无该级别出空状态；三通道每个可见面板底部都有相关面板行且不指向自身、不跨通道；功能坞「放大到弹窗」打开后弹窗标识为「功能坞面板 · 放大查看」、关闭回到原面板；HTTP 非法 URL / 次数越界标红并禁用发送、合法显示校验通过。

### 26.3.3 界面全面审计（`v3.142`，原型 v3.26）

> 目的：把「界面是否全面完善」变成可重复执行的检查，而不是靠翻页目测。审计覆盖**原型渲染完整性**（所有页面 / 面板 / 功能坞 / 对话框 / 弹窗 / Sheet / 浮层都能渲染且结构完整）与**三层文档一致性**（原型 banner、描述层版本与计数、规范基线）。

| 审计面 | 覆盖范围（原型 v3.26） | 通过标准 |
|---|---|---|
| 桌面页面 | 3 平台（Windows / Linux / macOS）× 5 页面（工作台 / 应用 / Web / 诊断 / 微信） | 渲染不抛异常；含 `deck-desktop` 壳、标题栏；工作台 / 应用 / Web 含工具栏 / 状态栏 / 顶栏；工作台 / 应用含左侧选择列表 |
| 窗口态 | 最小化 / 最大化 / 关闭 | 分别出现 `win-min-hint` / `deck-max` / `win-closed` |
| 面板体 | 三通道全部可见面板（63 个面板，按通道可见 71 项） | 有 `.dp-title`、≥2 个 `.kpi`、≥1 个 `data-act`、底部 `.dp-related`、无空 `tbody` |
| 功能坞 | 三通道全部 `dock` 面板（34 个） | 含 `dock-head` / `panel-expand` / `dock-body` / `dock-foot` |
| 对话框 | 9 个固定对话框（抓包 / 代理 / 上游 / 网卡 / 进程 / 会话 / 配置 / 关于 / HTTP 响应）+ 改键窗 | 含 `dlg-head` / `dlg-body` / `dlg-foot` 与关闭按钮 |
| 面板弹窗 | 三通道全部面板（29 个复杂面板 + 34 个功能坞放大） | 含 `dlg panel-dlg` / `panel-dlg-body` / 关闭按钮；标识区分「复杂面板 · 弹窗」/「功能坞面板 · 放大查看」 |
| 移动端 | 3 平台（Android / iOS / 鸿蒙）× 5 页面 + 全部 `mobile:true` 面板 Sheet | 含 `deck-mobile` / `phone-<平台>`；非诊断 / 微信页有 `m-tabbar`；Sheet 含 `m-sheet full` / `ms-body` / 关闭与主操作 |
| 微信工作台 | 桌面 4 页签 + 未同意 / 模块禁用 / 存储弹窗 / 画像弹窗 + 移动端 | 各状态渲染不抛异常且门控文案齐全 |
| 浮层 | 命令面板（含无结果）、应用选择器、6 组工具菜单、字节查看器（桌面 / 移动）、右键菜单（桌面 / 移动）、规范侧栏 | 结构类名与空态类名存在 |
| 文本质量 | 全部渲染输出 | 无 `undefined` / `NaN` / `[object Object]` / 「未实现」/「面板不存在」；24 类标签开闭平衡 |
| 文档一致性 | 31 个原型 JS banner、`docs/ui-spec/README.md` 版本与动作计数、`screens.md` / `global.md` / `prototype-vs-src.md` front-matter、规范基线 | 原型版本 v3.26 一致；动作 231（`js/**` 225 + HTML 6）；`ui-spec.js --check` 与 `doc-lint.js` 通过 |

**审计结论（`v3.142`）**：268 个渲染面 0 异常、0 结构缺失；发现并修正的全是**文档与注释漂移**（原型文件头 banner 版本、`spec-panels.js` 注释计数、描述层 README 的版本与动作计数、三份手写契约的 front-matter 原型版本、规范内 3 处旧基线），界面实现本身无需改动。

**新增界面时的审计不变量**：① 新面板 → `.dp-title` + 2–4 个 `kpi` + ≥1 个 `data-act` + 非空内容或空状态 + 相关面板行；② 新功能坞 → 标题栏含放大按钮；③ 新对话框 → 三段结构（头 / 体 / 脚）与关闭；④ 移动 Sheet → 必须给主操作；⑤ 新 `data-act` → 归入 `actions.md` 动作域且 `buttons.check.js` 有处理器；⑥ 改动原型 → 同步 `docs/ui-spec/`（`node tools/ui-spec.js` 重建生成物）与规范基线版本。

### 26.4 逐面板功能与按钮清单（工作台 22 面板）

> 说明：每行 = 一个可点击控件/按钮的**明确行为**。所有写操作都走应用用例；表格中的“失败”列是 UI 必须可见的反馈（不是静默）。
> **落地现状（`v3.44`）**：22 个面板全部在 `WorkspacePanelCatalog` 登记并经 `IPanelService` 暴露（见 §26.3）；`PanelWorkbenchPage` 已落地真实内容的面板 9 个：`detail`（详情树 + 字节，复用 `DetailDock`）、`packet`（封包字节，含封包选择器与 `HexTextView`）、`home`（欢迎 / 近期会话 / 快捷键）、`stats`（`TrafficStatsSummary` 指标卡 + 按协议 / 流排行）、`compare`（`ComparePanel` + `PacketDiff` 行差异与统一 diff）、`log`（`LogPanel` 级别 / 来源 / 搜索筛选、暂停、清空视图、复制、导出 `.log`）、`toolbox`（复用 `ToolboxPage`）、`decoder`（`DecoderPanel`：清单 + 编解码 + 中文失败原因）、`values`（`ValuesPanel`：封包 / 简单值 / 表达式三类取值 + 分类管理与方案导入导出，行内错误与复制 / 删除）。其余 11 个面板中，拦截器 / 修改器 / 回复器 / 重定向 4 个（v3.48）由 `RuleShellPanel` 承接：顶部保留不可用横幅（原因 + 缺什么），下方规则可新增 / 编辑 / 勾选 / 启停 / 上下移 / 删除（仅本地草稿，状态栏明示不会生效），详见 §26.4.3 / §26.4.4 / §26.4.7 / §26.4.9。后续：发送器 / HTTP 发送器于 `v3.61`、API / MCP / 更新于 `v3.63`、AI Provider 于 `v3.64`、WebHook / 转发器于 `v3.65` 落地真实内容，至此 22 个面板全部为真实内容；模块未加载或能力未接线时仍按 `Resolve` 门控显示「不可用 + 原因 + 下一步动作」（`WKS-2002`），不显示禁用按钮堆（W6）。

#### 26.4.1 详情（Inspect · `detail`）

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 包行单击 / ↑↓ | 选中包并刷新详情；未选中时显示空态引导 | `SelectPacketUseCase`；包已被淘汰 → 空态 + `WKS-2002` |
| ⋯ / 右键 / Shift+F10 | 打开上下文菜单（§24） | `ShowContextMenuUseCase` |
| 关闭 × | 收起详情面板（布局记忆） | `WorkspaceLayoutService` |
| 查看二进制与文本 | 打开 §24 查看器 | `InspectPacketBytesUseCase` |
| 添加备注 | 打开备注编辑器（§14.3） | `ManagePacketNotesUseCase`；失败保留草稿 |
| AI 分析 | 触发洞察管线，进度与证据可跳转 | `AnalyzeTrafficUseCase`；离线兜底 |
| 改包草案 | 生成 `ModificationPlan` 并进入预览 | `ModifyTrafficUseCase`；校验失败列出字段原因 |
| 快速筛选 chip（协议/应用/状态） | 追加筛选条件 | `ApplyFilterUseCase` |

#### 26.4.2 封包（Inspect · `packet`）

| 控件/页签 | 行为 | 归属与失败 |
|---|---|---|
| 页签 `字节流` | 复用 §24 Hex/文本双栏（行号/标尺/查找/备注） | `PacketBinaryViewService` |
| 页签 `解析/解密` | 展示协议树与字段；解密来源需显式开启 | `PacketPresentationService`；无密钥 → 来源不可用原因 |
| 页签 `文本` | 载荷按有效编码展示（回退标注） | `HexFormat.ToText` |
| 页签 `Xml` / `Json` | 可解析载荷格式化；不可解析显示原文 + 原因 | `PacketPresentationService`；解析失败不抛异常 |
| 搜索文本 / 搜索字节（单选） | 在当前页签内查找并高亮 | 复用 `ByteSearch`；无命中显示 0 结果 |
| 复制 / 另存 | 复制当前页签内容 / `.bin` 导出 | `ExportDataUseCase`；明文需二次确认 |

#### 26.4.3 拦截器（Modify · `intercept`）

> **落地现状（`v3.60`）**：按 W6 保留顶部横幅（原因 + 缺什么 + 重试），横幅下方是 `RuleShellPanel`——规则经 `RuleService` 落到真实规则存储（新增 / 编辑 / 勾选 / 启停 / 上下移 / 删除 / 热加载），表单映射为 `breakpoint` 规则（`PathRegex` 条件、`Phase=Request`），「空规则不可启用」在面板与服务两处校验；「试跑当前会话」由启用规则在真实事务上累计命中并刷新「命中」列。转发侧断点已接入（`v3.113` / `v3.114`）：命中 `breakpoint` 规则的明文 HTTP 请求与解密 HTTPS 每个连接的首个请求，在连接上游前暂停，横幅下方新增「断点等待队列」（`RuleService.ActiveBreakpoints`，1.5 s 轮询、面板不可见时跳过），每项给「放行」（`ResumeAsync`，按原请求转发，可带方法 / 同主机 URL / 请求头修改）/「中止」（`AbortAsync`，代理回 403），5 分钟自动放行超时；keep-alive 后续请求、HTTP/2 解密分支不暂停，改正文与跨主机改名不支持，横幅如实标注。

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 添加规则 | 新增一行（默认空条件，未启用），聚焦规则名 | `ManageInterceptRulesUseCase`；空条件不可启用 |
| 删除规则 | 删除选中；启用中需确认 | 同上；删除失败回滚列表 |
| 全选/全否 | 批量勾选（不改变启用态） | UI 本地 |
| 启用/停用 | 切换启用；重复启用幂等 | `InterceptRuleStore`；写失败恢复原态 |
| 导入/导出（全部/选中） | JSON 文件导入导出（不含载荷） | `IRuleStore`；版本不兼容 → 明确错误 |
| 规则双击 | 打开条件编辑器（语法与显示过滤同源） | `InterceptMatchEvaluator`；语法错误行内提示 |
| 队列区：放行 / 中止 | 放行按原请求转发，中止由代理回 403；未处理时 5 分钟自动放行 | `IBreakpointController`；暂停不存在 → 提示并可刷新队列 |
| 队列：暂停接管 | 暂停新增拦截（已排队仍处理） | `IBreakpointController`；状态栏显示 |

#### 26.4.4 修改器（Modify · `modifier`）

> **落地现状（`v3.60`）**：字段为「目标字段 / 操作 / 值」，条件列显示三者拼接；保存映射为 `rewrite-request` 规则（目标 `url` / `path` / `body` / `header:名称`，操作「替换 / 删除」，`url|body` 拒绝删除），规则读写真实存储并可试跑累计命中；真正改写转发流量仍需代理侧 HTTP 重序列化管线（横幅如实标注）。「添加 HTTP 规则」快捷入口与规则导入 / 导出本轮未做。

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 添加规则 / 添加 HTTP 规则 | 新增通用或 HTTP 专用规则 | `ManageModifierRulesUseCase` |
| 删除 / 启用 / 停用 | 规则生命周期 | `ModifierRuleStore` |
| 上移 / 下移（序号） | 调整执行顺序（按序号从小到大） | 同存储；冲突时重新编号 |
| 规则编辑 | 选择目标字段（`FieldTarget`）+ 操作（替换/插入/删除/正则） | `ModificationEngine.Validate`；不合法字段高亮 |
| 预览 | 干跑展示改后字节与长度变化 | `ModificationEngine.Preview`；不提交 |
| 导入/导出 | JSON 规则包 | 版本校验 |

#### 26.4.5 发送器（Send · `composer`）

| 控件/页签 | 行为 | 归属与失败 |
|---|---|---|
| 页签 `TCP协议` / `UDP协议` / `WebSocket协议` | 切换方案类型；切换保留各自方案 | `SenderSchemeStore` |
| 新增方案 / 删除方案 | 方案增删（默认方案不可删） | 同上；删除需确认 |
| 添加封包 / 添加明文封包 / 删除封包 | 从当前选中包加入方案或直接输入明文 | `PacketComposer`；无选中 → 提示先选包 |
| 循环模式（列表循环/逐个循环） | 决定发送顺序 | `ComposerService` |
| 循环次数（无限制/指定） | 指定次数必须 ≥1 | 校验失败按钮禁用 |
| 间隔范围（毫秒，随机） | 每次发送在区间内随机等待 | 范围非法 → 行内错误 |
| 开始发送(F8) / 停止(F9) | 启动/中断；发送包追加尾部序号并标记来源 | `SendPacketsUseCase` / `IPacketSender`；连接失败逐条标注 |
| 工具栏：全选/全否、导入/导出 | 方案批量操作 | 同存储 |
| 发送进度 | 已发/失败/剩余计数与当前包高亮 | UI；失败可重试单条 |

> **落地现状（`v3.67`）**：发送经 `NetLens.Services.Replay.ComposerService`（校验传输 / 主机 / 端口 / Hex 载荷 / 次数 1–1000 / 间隔 0–600000，解析 IP 或 DNS（优先 IPv4），组装 `SendPlan` 委托 `IPacketSender`，失败归一 `composer.send_failed` / `composer.resolve_failed`）；界面仍为「传输 / 目标 / Hex 载荷 / 次数 / 间隔」最小表单，状态行显示成功次数、字节数、耗时与目标端点。发送方案 CRUD 已服务化（`ListSchemes` / `SaveScheme` / `DeleteScheme` + `config/composer-schemes.json`）但方案管理 UI 未接入；添加封包 / 明文封包、列表循环 / 逐个循环、进度高亮与单条重试仍按规范为规划。

#### 26.4.6 HTTP 发送器（Send · `http-composer`）

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 新增方案 / 删除方案 | 方案管理 | `SenderSchemeStore` |
| 添加请求 / 删除请求 | 请求行增删；选中行在下方编辑 | `HttpRequestComposer` |
| 请求编辑器：方法 / URL / 头 / 体 | 编辑并校验（URL 必须 http/https；头按 RFC 校验） | 校验失败保存禁用 |
| 循环模式 / 次数 / 间隔 | 同发送器 | `ComposerService` |
| 开始发送 / 停止 | 顺序发送；非幂等方法不自动重试 | `SendPacketsUseCase`；4xx/5xx 记录响应摘要 |
| 导入/导出 | 方案 JSON | 版本校验 |
| 响应查看 | 展示状态码/头/体，可“回抓关联” | `RecaptureCorrelationService` |

> **落地现状（`v3.61`）**：落地为「方法 / URL / 头 / 体」单次发送——经 `ComposerInput` 校验后由 `ReplayService.ResendRequestAsync` 以明文 http 新建连接发送（`Host`、`Content-Length`、`Connection: close` 由重放层补齐），状态行如实标注「未回抓响应」「https 请走代理抓包」。方案管理、多请求列表编辑、循环模式 / 次数 / 间隔、导入导出与响应查看（含回抓关联）仍按规范为规划。

#### 26.4.7 回复器（Modify · `responder`）

> **落地现状（`v3.60`）**：字段为「匹配条件 / 回发内容」，条件列显示回发内容；保存映射为 `mock-response` 规则（`statusCode=200` + 回发内容），规则读写真实存储并可试跑累计命中；自动回发与频率限制仍需代理侧注入阶段（横幅如实标注）。

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 添加规则 / 删除 / 启用 / 停用 | 规则生命周期 | `ResponderRuleStore` |
| 规则编辑（匹配条件 + 回发内容/引用包） | 保存前校验匹配语法与回发长度 | `ResponderEngine.Validate` |
| 频率限制（每流/每分钟） | 防回发风暴；默认 60/min，可调 | `AutoResponderStage`；超限丢弃并计数 |
| 导入/导出 | JSON 规则包 | 同存储 |
| WebHook 接管提示 | 显示“请求/响应域由 WebHook 接管，本面板规则暂不生效”与恢复按钮 | `AutomationGate` |

#### 26.4.8 取值器（Analyze · `values`）

> **落地现状（`v3.47`）**：本表七行已全部落地。取值纯逻辑在 `NetLens.Services.Values.PacketValueReader`（整数 1/2/4/8 字节、浮点 4/8 字节均按大端；字节数组 Hex；字符串 UTF-8），值模型与求值在 `ValueSetEvaluator`（`PacketValueItem` / `LiteralValueItem` / `ExpressionValueItem`，按名索引 + 结果缓存，`MaxSteps = 10_000`），表达式解析在 `ValueExpression`（白名单函数 `lower / upper / trim / len / hex / num / sub / replace / concat` + `{引用}` + 字面量，`MaxDepth = 32`），方案文档在 `ValueSetDocument`（`schemaVersion` = 1，导入先校验版本再解析值）。界面 `ValuesPanel`：来源芯片（从封包 / 简单值 / 表达式）、类型芯片、偏移 / 长度 / 内容框、「从当前包取值」或「求值」、「全部重算」/「清空列表」、右键复制 / 删除；分类行（未分类 + 自定义分类芯片、新分类名输入、「新增分类」/「删除分类」、「导入…」/「导出…」），新值归入当前选中分类，删除分类时其下值移入未分类（不丢值）；名称留空自动命名，同名提交替换。循环引用在求值栈上检测并报完整路径，只标错该值、其他值照常求值。值分类是界面态（`ValuesPanel` 内），不落盘——「方案 JSON」即分类 + 值定义的唯一持久化形态。

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 新增分类 / 删除分类 | 值分类管理 | `ValueSetDocument`（分类为界面态，随方案导入 / 导出）；删除分类时其下值移入未分类 |
| 添加简单值 | 名称/类型（整数/浮点/字节数组/字符串）/内容 | 类型解析失败行内提示 |
| 从封包取值 | 选择包 + 索引 + 长度 + 数据类型 | 越界 → 显示可用范围 |
| 添加表达式 | 白名单函数与 `{引用}`；保存时检测循环引用 | `ValueExpression` + `ValueSetEvaluator`；步数上限 10k |
| 删除值 / 刷新 | 删除与重算“最后一次取值结果” | 循环引用 → 该值标错，不影响其他值 |
| 导入/导出 | 方案 JSON | 版本校验 |
| 复制取值结果 | 按类型复制（Hex/文本/数值） | UI |

#### 26.4.9 重定向（Modify · `redirect`）

> **落地现状（`v3.60`）**：两个添加入口（`添加 TCP 重定向` / `添加 HTTP 重定向`，后者预填协议 `HTTP`），字段为「协议 / 原地址 / 重定向至」；保存映射为 `redirect` 规则（`protocol` / `from` / `to`），规则读写真实存储并可试跑累计命中；连接目标改写已接入（`v3.113`）：命中 `redirect` 规则的请求由代理改连「重定向至」（HTTP 转发与 CONNECT 隧道均生效），只改 TCP 目标、不改请求字节与 Host / SNI，不做 https→http 协议降级（横幅如实标注）。

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 添加 TCP 重定向 / 添加 HTTP 重定向 | 新增规则（原地址支持 `*` 通配） | `RedirectRuleStore` |
| 删除 / 启用 / 停用 / 全选全否 | 规则生命周期 | 同存储 |
| 规则编辑（协议/原地址/重定向至） | 校验端口与通配位置 | 非法 → 行内错误，不可启用 |
| 导入/导出 | JSON 规则包 | 版本校验 |
| 命中计数（只读） | 显示最近命中与失败原因 | `RedirectStage`；目标不可达记 `RUL-200x` |

#### 26.4.10 流量统计（Analyze · `stats`）

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 统计模式单选（总长度/发送/接收/回环） | 切换折线序列 | `TrafficStatsService` |
| 统计周期下拉（1s/5s/10s/30s/1m/5m/10m/30m/1h） | 改变聚合桶 | 同服务；切换不丢历史点（≤60 点） |
| 禁用统计 / 重新统计 | 停止采样 / 清空并重新开始 | 禁用只停统计，不影响抓包 |
| 页签 `按进程统计` / `按 IP 和端口统计` | 切换表格维度 | 聚合器；Unknown 应用单列 |
| 表格列排序 | 按包数/字节数排序 | UI 本地排序 |
| 导出统计 CSV | 导出当前快照 | `ExportDataUseCase`；不含载荷 |

#### 26.4.11 封包比对（Analyze · `compare`）

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 添加数据（左/右） | 从选中包或粘贴 Hex/文本填入 | `PacketCompareService`；超 64KB 提示截断 |
| 保存 / 清空 | 保存比对快照到会话 / 清空两侧 | `ISessionStore` |
| 隐藏无差异行 | 只显示差异块 | UI 本地 |
| 差异导航（上一个/下一个） | 跳转差异块并高亮 | UI |
| 复制差异 | 复制为统一 diff 文本 | UI |
| 交换左右 | 交换两侧 | UI |

> **落地现状（`v3.67`）**：`PacketCompareService` 上移 `NetLens.Services.Codec`（`Compare` 调 `LineDiff`、`Page` 差异块分页，纯函数），应用层 `ComparePacketsUseCase` 提供 `PacketCompareDto` / `DiffBlockDto`（页大小 1–200 校验 `app.compare.invalid_page_size`）；`ComparePanel` 复用上移后的服务。保存比对快照到会话与差异导航高亮仍为 UI 本地 / 后续。

#### 26.4.12 解码器（Tool · `decoder`）

> **落地现状（`v3.44`）**：已落「解码 >> / << 编码」「复制结果 / 清空」与清单刷新（`DecoderPanel` + `DecoderViewModel`，清单与执行走工具箱 `ListDecodersUseCase` / `RunDecoderUseCase`，失败给中文原因且输出保持不变）。「添加 ▾ / 修改 / 删除」「发送/接收方向单选」仍待做（依赖 M22 `Automation` 侧的 `PluginFormatHub` / `DecoderCatalogService` 配置管理）。

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 列表行选择 | 选中解码器，启用下方测试区 | `DecoderCatalogService` |
| 添加 ▾（XOR/AES/DES/RC4/XXTEA/Protobuf/MessagePack/AMF/BSON/FlatBuffers/专用） | 新建解码器配置（声明式优先） | `IPacketFormat`/`ICodec`；缺少依赖 → 说明 |
| 修改 / 删除 / 刷新 | 配置生命周期；刷新重扫插件目录 | `PluginFormatHub`；失败保留旧列表 |
| 解码 >> / << 编码 | 对测试区输入执行单次转换 | `DecoderTestBench`；失败显示原因与偏移 |
| 发送/接收方向单选 | 选择方向相关的解码配置 | 配置缺失 → 提示 |
| 复制结果 / 清空 | UI | 不记录输入内容到日志 |

#### 26.4.13 工具箱（Tool · `toolbox`）

| 页签/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 页签：编码转换 / 进制转换 / 压缩解压 / 加密解密 / 时间戳 / 正则 / 随机密码 / 文件内容搜索 / 提取 | 切换工具页 | M22 `ToolCatalog`；工具不可用显示原因 |
| 编码转换：输入 + 一键转换 | 同时输出 ASCII/UTF-8/GB18030/Unicode/URL/Base64/Hex/MD5/SHA-1/SHA-256 | `EncodingConverter`/`HashTool`；非法输入行内标注 |
| Hex 大写/小写单选 | 影响 Hex 输出与复制 | UI |
| 进制转换 | 2/8/10/16 互转（大整数用字符串算法） | `RadixConverter`；溢出提示 |
| 压缩解压 | GZip/Brotli/Deflate 压缩与解压 | `CompressionTool`；解压体积上限 64MB（防炸弹） |
| 加密解密 | AES-GCM/CBC、DES（仅兼容测试）、RC4（仅解码展示） | BCL；密钥不落盘、不进日志 |
| 时间戳转换 | Unix 秒/毫秒 ↔ 本地/UTC（多时区） | `TimestampTool` |
| 正则表达式 | 匹配/替换/分组预览，500ms 超时 | `RegexTool`；超时中止 |
| 随机密码生成器 | 长度/字符集/排除易混淆 | `RandomSecretTool`；仅本地 |
| 文件内容搜索/提取 | 选择本地文件，按关键词/正则提取片段 | 只读、分块；不缓存文件内容 |

#### 26.4.14 日志（Service · `log`）

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 等级筛选（Trace/Debug/Info/Warn/Error） | 过滤显示（不改 sink） | `LogPanelViewModel` |
| 来源筛选（模块/服务/UI） | 按前缀过滤（`CAP`/`MOD`/…） | 同 VM |
| 搜索框 | 关键字过滤（脱敏后文本） | 本地过滤 |
| 暂停/继续滚动 | 冻结视图便于阅读 | UI |
| 清空视图 | 只清视图，不删日志文件 | UI；提示 |
| 导出诊断包 | 打包日志/配置/计数（不含载荷） | `DiagnosticsUseCase`；隐私确认 |

#### 26.4.15 API（Service · `api`）

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 启动服务 / 停止服务 | 绑定端口并开始监听 / 排空并停止 | `ControlLocalServiceUseCase`；端口占用 → 可操作错误 |
| 端口输入 | 校验 1024–65535；保存后需重启生效 | `RuntimeServiceState` |
| 仅回环开关（默认开） | 关闭时必须显式确认风险 | `ApiHost`；非法组合拒绝保存 |
| Token（生成/复制/重置） | 生成随机 token，仅存 `ISecretStore` | 只回 `HasToken`；不显示历史 token |
| 接口目录 | 列出端点、方法、示例 | `ApiEndpointCatalog` |
| 示例代码页签（Python/C#） | 复制示例（含当前端口，不含 token） | UI |
| 请求日志（最近 50 条） | 端点/耗时/状态码 | 不记载荷 |

> **落地现状（`v3.63`）**：`LocalApiService` + `ApiPanel` / `ApiViewModel` 已落地上述全部控件；端口占用、非法端口、非回环未确认均以中文写入状态行；Token 只存进程内存（不落盘、不写日志），新 Token 仅显示一次；`/api/v1/tools` 输出 `ProtocolToolCatalog.All` 37 项；请求日志只记时间 / 方法 / 路径 / 状态码 / 耗时（不含查询串与载荷）。

#### 26.4.16 WebHook（Service · `webhook`）

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 启动服务 / 停止服务 | 启动回调接收与出站分发 | `WebHookDispatcher`；目标未配置则按钮禁用 |
| 接口地址输入 | 校验 URL（http/https） | 非法 → 行内错误 |
| 接管域（请求/响应） | 勾选由 WebHook 接管的域 | `AutomationGate`；接管时列出让位规则 |
| 一键恢复内置规则 | 解除接管并恢复规则 | `AutomationGate`；状态栏同步 |
| 测试回调 | 发送固定样例并展示响应 | 5xx/超时显示原因；`HOK-200x` |
| 决策测试 | 发送固定样例请求摘要并展示外部决策结果（放行 / 拒绝 / 回落内置规则） | `DecideAsync`；回落记 `RUL-2006`，命中记 `HOK-1002` |
| 帮助页签（功能/示例） | 本地静态内容 | 不加载远程页面 |

#### 26.4.17 转发器（Service · `forwarder`）

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| 启用转发器 / 停止转发器 | 启停出站转发 | `ForwarderDispatcher` |
| 并发数（1–16） / 队列上限（≤100000） | 预算设置；保存后生效 | 越界拒绝保存 |
| 转发目标地址 + 测试转发地址 | 校验 URL 并发送样例 | 失败显示状态码/原因 |
| 保存配置 | 持久化到 `RuntimeServiceState` | 原子写；失败保留旧值 |
| 规则表（名称/匹配条件/启用/序号） | 增删、启停、排序、导入导出 | `ForwarderRuleStore` |
| 全选/全不选 | 批量勾选 | UI |
| 丢弃计数（只读） | 队满丢弃与失败计数 | `FWD-200x` |

> **落地现状（`v3.65`）**：`NetLens.Modules.Automation`（`AutomationModule` / `AutomationGate` / `AutomationBudget` / `InMemoryAutomationRuleStore` / `WebHookDispatcher` / `ForwarderDispatcher`）+ `AutomationService` + `WebHookViewModel` / `WebHookPanel` + `ForwarderViewModel` / `ForwarderPanel` 已落地；`WorkspacePanelCatalog` 的 `Features` 增 `webhook` / `forwarder`、`Modules` 增 `automation`，面板工作台 **22 面板全部为真实内容**。WebHook：启动前校验 `http/https` 绝对 URL，目标未配置时启动按钮禁用，接管域互斥（同一时刻仅 WebHook 或转发器之一，内置规则让位），测试回调发送固定样例并展示响应（失败标注 `HOK-2001`），支持一键恢复内置规则（停止分发器、解除接管、两域规则恢复默认）与规则表增删启停排序 / 恢复默认；转发器：并发 1–16、队列上限 ≤100000 越界拒绝保存并保留旧值，目标地址 + 测试转发，规则表支持增删启停排序 / 全选与批量启停删除 / JSON 导入导出，丢弃计数只读（队满 `FWD-2002`、熔断 `FWD-2003`）；配置原子写入 `config/automation.json`（`RuntimeServiceState` 统一服务开关仍为后续）。**未做**：`WebHookRuleEngine` 规则匹配与抓包管线自动触发、转发器自动入队、移动端面板布局。
> **落地现状（v3.94，F74）**：`WebHookPanel` 新增「决策测试」按钮（`WebHookViewModel.TestDecisionAsync` → `AutomationService.DecideWebHookAsync`）——发送固定样例请求摘要并展示外部决策结果（放行 / 拒绝 / 回落内置规则与 HTTP 状态码），回落记 `RUL-2006`、命中记 `HOK-1002`；代理明文 HTTP 转发侧接入决策闸（见主文档 §4.4 / v3.94）：拒绝直接回 403、放行让内置规则让位、回落走内置规则。

#### 26.4.18 MCP / 更新 / 主页（System · `mcp` / `update` / `home`）

| 面板/控件 | 行为 | 归属与失败 |
|---|---|---|
| MCP：启动/停止 | 启动 JSON-RPC 服务并展示连接信息 | `McpServerHost`；端口占用提示 |
| MCP：复制 mcp.json 配置 | 生成当前路径/端口的客户端配置片段 | `McpConfigExporter`；不直接改 IDE 配置 |
| MCP：帮助页签 | 本地说明与工具清单 | 静态内容 |
| 更新：检查更新 | 查询 GitHub Releases（ETag/限流退避） | `CheckForUpdatesUseCase`；限流显示下次可用时间 |
| 更新：渠道（Stable/Beta/Nightly） | 切换渠道并重新检查 | `UpdateSettingsViewModel` |
| 更新：下载/应用/回滚 | 计划 → 安全门禁 → 下载 → 应用/回滚 | `UpdateService`；被阻塞时列出原因 |
| 更新：热插拔管理 | 查看可热插拔单元与状态 | `HotSwapService` |
| 主页：近期会话 | 打开最近会话（本地） | `RecentSessionsService` |
| 主页：导入 | pcap/pcapng/har/saz/chlsj（按能力） | `ImportSessionUseCase`；格式不支持明确提示 |
| 主页：帮助/快捷键 | 本地帮助与快捷键表 | 静态内容 |

> **落地现状（`v3.63`）**：MCP 侧 `McpServerService` + `McpPanel` / `McpViewModel` 已落地启停、连接地址、工具清单、`mcp.json` 复制与本地帮助（POST `/mcp` JSON-RPC 2.0，3 个只读工具，仅回环）；更新侧 `UpdateViewModel` / `UpdatePanel` 已落地版本 / 渠道切换（Stable·Beta·Nightly）、检查更新、生成计划、回滚最近与热插拔组件表，组合根 `IReleaseFeed` 为 `UnsupportedReleaseFeed` 时如实显示「版本源不可用」；下载 / 应用按钮待真实版本源接入。

#### 26.4.19 AI Provider（System · `ai`）

| 控件/按钮 | 行为 | 归属与失败 |
|---|---|---|
| Provider 列表 | 列出内置 Provider（OpenAI 兼容 / DeepSeek / 本地 Ollama / 自定义）与是否已设 Key、是否当前生效；点行回填表单 | `AiProviderSettingsService.GetSummariesAsync`；失败写状态行 |
| 地址 / 模型编辑 + 保存配置 | 校验 http/https 绝对 URL 与非空模型；保存到 `config/ai-providers.json`（不含 Key） | `AiProviderCatalog` / `AiProviderSettingsService.SaveProviderAsync`；非法 → 中文原因 |
| API Key（保存 / 空白清除） | Key 只写 `ISecretStore`（当前内存实现），界面只回是否已设置、不回显 | `SetApiKeyAsync` / `HasApiKeyAsync`；超长拒绝 |
| 设为当前 / 关闭 AI（离线） | 设置当前生效 Provider 或置空走离线回退 | `SetActiveAsync`；未知标识拒绝 |
| 测试连接 | 用选中 Provider 发一条脱敏后的真实请求，显示耗时、模型与回答或失败原因 | `TestAsync` + `AiEngineRouter`；未配置 / 失败 → 降级离线并记 `AI-2001` |
| 说明 | 脱敏范围、Key 不落盘、离线回退不伪装模型结论、仅支持 OpenAI Chat Completions 兼容单轮问答 | 静态内容 |

> **落地现状（`v3.66`）**：`NetLens.Modules.Ai`（`AiModule` / `AiProviderCatalog` / `OpenAiCompatibleProvider` / `AiToolRegistry` / `AiCircuitBreaker`）+ `AiProviderSettingsService` + `AssistantEngine` + `AiToolCatalog`（8 个只读工具）+ `ManageProvidersUseCase` + `AiProviderPanel` / `AiProviderViewModel` 已落地；`WorkspacePanelCatalog` 的 `Features` / `Modules` 增 `ai`，面板工作台 **22 面板全部为真实内容**（v3.65 起 WebHook / 转发器落地）；流式 SSE、工具自动调用闭环、包分析洞察管线仍为后续。

### 26.5 新增服务、用例与视图模型

| 层 | 新增项 | 职责 |
|---|---|---|
| 服务 | `WorkspaceLayoutService`（v3.43 落 `NetLens.Kernel.Workspaces`） | 面板注册解析、布局加载/保存（去抖 + 原子写）、能力门控 |
| 服务 | `ComposerService`（v3.67 落 `NetLens.Services.Replay`） | 发送校验 / DNS 解析 / 委托 `IPacketSender`、方案 CRUD 与 `config/composer-schemes.json` 持久化（循环发送与进度高亮仍为后续） |
| 服务 | `AutomationService`（v3.65 落 `NetLens.Services.Automation`） | WebHook/转发器启停、接管域、预算与计数快照、规则 CRUD / 导入导出、`config/automation.json` 持久化 |
| 服务 | `AssistantEngine` / `AiToolCatalog`（v3.66 落 `NetLens.Services.Ai`） | 问 / 解释包 / 诊断 / 总结 / 生成过滤建议（离线启发式兜底），8 个内置只读工具登记 |
| 服务 | `TrafficStatsService` | 周期聚合、按进程/端点分组、环形历史 |
| 服务 | `PacketCompareService`（v3.67 上移 `NetLens.Services.Codec`） | 按行差异 `LineDiff` 与差异块分页（纯函数） |
| 服务 | `ToolboxService` | 工具目录解析与执行门面（超时/体积上限） |
| 服务 | `DecoderCatalogService` | 解码器清单合并（内置 + 插件）、测试台执行 |
| 服务 | `PacketPresentationService` | 解析/文本/XML/JSON 投影（只读、缓存最近 N 包） |
| 应用 | `ManageSenderSchemesUseCase` / `SendPacketsUseCase` | 方案 CRUD 与发送编排 |
| 应用 | `ManageInterceptRulesUseCase` / `ManageModifierRulesUseCase` / `ManageResponderRulesUseCase` / `ManageRedirectRulesUseCase` | 规则 CRUD、启停、导入导出（统一 `IRuleStore`） |
| 应用 | `ManageValueLibraryUseCase` | 值定义 CRUD、求值与循环检测 |
| 应用 | `ComparePacketsUseCase` / `RunToolUseCase` / `GetTrafficStatsUseCase` | 比对/工具执行/统计查询 |
| 应用 | `ControlLocalServiceUseCase` | 代理/API/WebHook/MCP 启停、端口与 token 配置 |
| UI | `WorkspaceShellViewModel` | 工具栏/筛选/状态栏/服务开关 |
| UI | `PanelWorkbenchViewModel`（v3.43） | 面板工作台：22 面板清单、能力门控解析、布局记忆（`WorkspaceLayoutService`）、日志快照与 `WKS-1001` / `WKS-2002` |
| UI | `AiProviderViewModel` / `AiProviderPanel`（v3.64） | AI Provider 设置：列表 / 地址模型 / Key（只回状态）/ 当前生效 / 测试连接 |
| UI | `WebHookViewModel` / `WebHookPanel` / `ForwarderViewModel` / `ForwarderPanel`（v3.65） | WebHook / 转发器：启停、地址与预算校验、测试、接管域与一键恢复内置规则、规则表与导入导出、丢弃计数只读 |
| UI | `PanelDockViewModel` | 面板页签、显隐、宽度、三态 |
| UI | `ComposerViewModel` / `HttpComposerViewModel` | 发送器与 HTTP 发送器 |
| UI | `InterceptRulesViewModel` / `ModifierRulesViewModel` / `ResponderRulesViewModel` / `RedirectRulesViewModel` | 规则面板 |
| UI | `ValueLibraryViewModel` / `TrafficStatsViewModel` / `PacketCompareViewModel` | 取值器/统计/比对 |
| UI | `ToolboxViewModel` / `DecoderPanelViewModel` / `LogPanelViewModel` | 工具箱/解码器/日志 |
| UI | `LocalServiceViewModel` / `McpPanelViewModel` / `HomeViewModel` | 本地服务/MCP/主页 |

> 这 8 个**领域界面服务**与 11 个用例已在主文档 §5 表尾 / §6.1 表尾建立跨文档索引（v3.12 审计 E4）；数量上限：UI 界面服务 **≤12 个**（当前 8），与核心服务 ≤36 分开统计，见主文档 §5.1。**不要与 §30.3 的 13 个框架级 UI 服务契约混算**：后者是调度 / 导航 / 弹窗 / 主题等基础设施（上限 13），两组不重名、分开统计。

### 26.6 新增模块与宿主

#### 26.6.1 M21 `NetLens.Modules.Automation`（120 KB）

| 组件 | 职责 | 关键约束 |
|---|---|---|
| `WebHookRuleStore` / `WebHookRuleEngine` | WebHook 规则匹配（请求/响应阶段） | 规则语法与 Filtering 同源；命中可返回 放行/丢弃/改写 指令 |
| `WebHookDispatcher` / `WebHookClient` | 出站回调、超时、重试策略（仅幂等 GET/测试） | 默认超时 2s；每目标并发 ≤ 4；失败按策略放行并记 `HOK-200x` |
| `ForwarderRuleStore` / `ForwarderDispatcher` | 将命中流量以 JSON 转发到目标 HTTP 端点 | 有界队列（默认 10000）；队满丢弃并计数；不阻塞抓包 |
| `ForwarderQueue` / `ForwarderClient` | 并发发送、健康检查、指数退避 | 并发 1–16；目标连续失败熔断 30s |
| `AutomationGate` / `AutomationDomain` | 接管域所有权（WebHook vs 内置规则） | 唯一所有者；切换需释放旧所有者；UI 必须可见 |
| `AutomationBudget` | 每秒回调/转发配额 | 超限丢弃并计数（不排队膨胀） |

契约：`IWebHookDispatcher` / `IForwarderDispatcher` / `IAutomationGate` / `IAutomationRuleStore`；事件码 `HOK-*` / `FWD-*`。**不含**任何会员/计费逻辑。

> **落地现状（`v3.65`）**：`NetLens.Modules.Automation` 已落地（仅依赖 Kernel，ArchTest 守护）：`AutomationModule`（描述符 `automation`，可选懒加载 `OnFeatureUse`）、`AutomationGate`（`AutomationDomain` 唯一所有者）、`AutomationBudget`（每秒配额，超限丢弃计数）、`InMemoryAutomationRuleStore`（WebHook / 转发器两域默认规则与 CRUD）、`WebHookDispatcher`（2 秒超时、并发 ≤ 4、每秒配额 20、fail-open 记 `HOK-200x`）、`ForwarderDispatcher`（有界队列、并发 1–16、队满丢弃记 `FWD-2002`、连续失败 3 次熔断 30 秒记 `FWD-2003`）。契约在 `NetLens.Kernel.Contracts.AutomationContracts`；事件码 `HOK-1001` / `HOK-2001`–`2003`、`FWD-1001` / `FWD-2001`–`2003` 已登记 `LogEvents` / `LogEventIdRegistry` / 事件码总表。**未做**：`WebHookRuleEngine` 规则匹配与管线挂钩、`ForwarderQueue` / `ForwarderClient` 独立拆分（当前合并在分发器内）。
#### 26.6.2 M22 `NetLens.Modules.Toolbox`（80 KB）

| 组件 | 职责 | 约束 |
|---|---|---|
| `ToolCatalog` / `IToolboxCatalog` | 工具声明（Id/分类/输入输出类型/限制） | 纯元数据；可被 UI/CLI/MCP 共用 |
| `EncodingConverter` / `HashTool` | 文本/编码/Hex/Base64/URL/哈希 | 分块处理；哈希不可逆提示 |
| `RadixConverter` | 2/8/10/16 大整数互转 | 字符串算法，避免溢出 |
| `CompressionTool` | GZip/Brotli/Deflate 压缩与解压 | 解压上限 64MB；超限中止 |
| `RegexTool` | 匹配/替换/分组 | 500ms 超时；不执行用户脚本 |
| `TimestampTool` / `RandomSecretTool` | 时间戳与时区、随机密码 | 仅本地；随机源用 `RandomNumberGenerator` |
| `IToolInvoker` | 统一执行门面（超时、取消、结果） | 不访问网络/文件（文件搜索工具除外，且只读分块） |

事件码 `TLB-*`；工具结果不写日志内容。

#### 26.6.3 `NetLens.Api`（本地 REST 宿主）

| 组件 | 职责 | 约束 |
|---|---|---|
| `ApiHost` | 启动/停止、端口绑定、请求循环 | 默认仅 `127.0.0.1`；与 UI 共享 DI 容器与应用用例 |
| `ApiEndpointCatalog` | `POST /api/send`、`/api/target/clear`、`/api/target/list`、`/api/packet/count`、`/api/packet/list`、`/api/packet/get` | 响应统一 `{ code, message, data }`；字段 camelCase |
| `ApiTokenAuthenticator` | Bearer token（仅存 `ISecretStore`） | 常量时间比较；失败 `401` 不泄露细节 |
| `ApiRateLimiter` | 每分钟请求上限 | 超限 `429` + `Retry-After` |
| `ApiDtoJsonContext` | STJ 源生成（AOT 友好） | 不反射 |
| `ApiAuditLog` | 端点/耗时/状态码 | 不记载荷/token |

事件码 `API-*`；**默认关闭**；开关状态归 `RuntimeServiceState`（§26.8）。

### 26.7 状态与 SSOT 增补（与 §15.1 一致）

| 状态 | 单一事实源 | 持久化 | 说明 |
|---|---|---|---|
| 面板布局/显隐/宽度/激活 | `WorkspaceLayoutState`（`NetLens.Kernel.Workspaces` · `WorkspaceLayoutService`） | `config/workspace.json`（`JsonWorkspacePanelStateStore`） | 去抖 500ms、原子写；坏文件备份 `.bad` 并回退默认（`WKS-2001`） |
| 发送方案（TCP/UDP/WS/HTTP） | `SenderSchemeStore`（Rules） | 会话库或用户配置 | 方案与包引用分离；分包不可跨会话复用 |
| 拦截/修改/回复/重定向/转发/WebHook 规则 | `IRuleStore`（`kind` 列区分） | SQLite `rules` 表 | 启用态在规则行；**服务启停**在 `RuntimeServiceState` |
| 取值定义与最后一次结果 | `ValueLibrary` | 用户配置 | 结果只是展示缓存，不作为事实 |
| 本地服务开关/端口/接管域 | `RuntimeServiceState`（UI 外壳 + 服务） | `config/services.json` | 状态栏与面板共读同一状态 |
| 流量统计快照 | `TrafficStatsService` | 内存环形（≤60 点） | 不持久化；导出为 CSV |
| 日志 | `LogPipeline`（§11） | 文件 sink | 面板只读；清空仅清视图 |
| 更新/热插拔状态 | `IUpdateStateStore`（§19） | `updates/state.json` | 面板只读展示 |

### 26.8 失败、降级与事件码

| 场景 | 策略 | 事件码 | UI |
|---|---|---|---|
| 面板模块未安装/能力不可用 | 面板隐藏或显示“不可用 + 原因” | `WKS-2002` | 不显示禁用按钮堆，给出安装/切换路径 |
| 布局文件损坏/Schema 升级 | 回退默认布局并备份坏文件 | `WKS-2001` | 顶部一次性提示 |
| 发送目标不可达/协议不匹配 | 该条失败并继续下一条（可配停止） | `MOD-300x` | 行内失败原因 + 重试 |
| 方案/规则文件版本不兼容 | 拒绝导入，保留原数据 | `RUL-200x` | 明确“需要导出的最低版本” |
| 表达式错误/循环引用 | 该值标错，其他值可用 | `RUL-200x` | 行内红标 + 说明 |
| 正则超时/解压超限 | 中止并返回部分结果（丢弃） | `TLB-200x` | 显示超时/上限原因 |
| 转发队列满 | 丢弃新项并计数（不阻塞抓包） | `FWD-200x` | 状态栏“丢弃 N” |
| WebHook 5xx/超时/协议非法 | 按策略放行 + 计数；连续失败熔断 | `HOK-200x` | 面板状态“降级 · 放行” |
| API 端口占用/鉴权失败/限流 | 启动失败或 401/429 | `API-200x/300x` | 可操作提示（换端口/重置 token） |
| 比对输入超限 | 截断到 64KB 并提示 | `CMP-2001` | 顶部提示条 |
| 统计高负载 | 采样降级（1s→5s），不影响抓包 | `STA-2001` | 面板角标“已降级” |

事件码前缀已在 §11.7 增补：`WKS` / `API` / `HOK` / `FWD` / `TLB` / `CMP` / `STA`。

### 26.9 体积、依赖与性能预算

| 项 | 预算/约束 |
|---|---|
| M21 Automation | ≤ 120 KB（BCL + `HttpClient`；无三方 JSON） |
| M22 Toolbox | ≤ 80 KB（纯 BCL；压缩用 `GZipStream`/`BrotliStream`） |
| `NetLens.Api` | 桌面可选宿主 ≤ 900 KB（AOT 子集可裁剪）；不随 Agent |
| `NetLens.Kernel.Workspaces` | ≤ 10 KB（记录类型 + 接口） |
| Services / Application / UiKit | +30 KB / +20 KB / +20 KB |
| 依赖 | **不新增**三方依赖；API 服务器复用 `NetLens.WebConsole` 现有宿主实现（`HttpListener`/`TcpListener`），不引 Kestrel |
| 面板切换 | 已加载面板 P95 ≤ 50 ms；首次懒加载 ≤ 400 ms（骨架先行） |
| 统计聚合 | 10,000 包/秒负载下每秒聚合 ≤ 2 ms |
| 比对 | 2×64 KB P95 ≤ 20 ms |
| 工具执行 | 单次 ≤ 5 ms（哈希 ≤ 256 KB）；正则应 ≤ 500 ms 上限 |
| API 列表 | 1,000 行 P95 ≤ 15 ms（分页 ≤ 200/页） |

### 26.10 落地步骤与验收清单

**落地步骤**

1. Kernel：`NetLens.Kernel.Workspaces` 模型/契约 + `WorkspaceLayoutService`（v3.43 已落地：显式注册 22 面板，`MobileAvailable` 子集）。
2. 规则面板：`IRuleStore` 增 `kind`，迁移/新增拦截、修改、回复、重定向规则存储；`InterceptRuleEngine`/`ResponderEngine`/`RedirectStage` 接入管线。
3. 发送：`SenderSchemeStore` + `ComposerService` + `PacketComposer`/`HttpRequestComposer`；`SendPacketsUseCase` 串联 §13 发送通道。
4. 工具与本地服务：M22 Toolbox、M21 Automation、`NetLens.Api`；`ControlLocalServiceUseCase` 与状态栏开关。
5. UI：`WorkspaceShellViewModel` + `PanelDockViewModel` + 18 面板 VM；移动端工具入口与只读子集。
6. 原型与文档：本文件 §26 + HTML 原型 v3.0；无头浏览器截图核对六端。

**验收清单（v3.0）**

1. 主工具栏 8 个按钮均有明确行为；捕获中「启动」禁用、「停止」可用；「重新开始」二次确认并清空会话（序号重新从 1 开始）。
2. 顶部筛选栏任一 chip 点击后列表即时更新，计数与状态栏一致；筛选不改变包序号、不丢包；“清空筛选”恢复全量。
3. 列表页签「批量解码」只对勾选包执行，失败行内标注，不影响其他行。
4. 22 个面板全部可打开；未安装模块/缺能力时显示原因而非空白；面板切换不丢当前包选中与滚动位置。
5. 拦截/修改/回复/重定向四个规则面板的 添加/删除/启用/停用/全选/导入/导出 均生效；规则写入失败时列表回滚原状态。
6. 发送器与 HTTP 发送器可保存方案、按循环模式/次数/间隔发送；F8/F9 对应开始/停止；发送后的包出现在列表尾部且序号递增。
7. 取值器支持简单值/从封包取值/表达式/合并；循环引用被拒绝并标注；表达式无 IO/反射能力。
8. 流量统计在周期切换后不丢历史点；禁用统计不影响抓包；按进程与按端点两表数值自洽。
9. 封包比对支持左右填入、隐藏无差异行、差异导航与复制；超 64KB 提示截断。
10. 工具箱 9 类工具可用；正则 500ms 超时、解压 64MB 上限生效；任何工具不写日志内容、不联网。
11. 解码器列表来自插件清单；测试区解码/编码首尾互逆（可逆算法）；失败显示原因与偏移。
12. API/WebHook/转发器默认关闭；API 默认仅回环且需 token；端口占用给出可操作错误；WebHook 接管域在 UI 明确可见且可一键恢复。
13. 状态栏服务开关与面板状态双向同步；关闭服务等待在途请求排空（≤2 s）后状态才变“已关闭”。
14. 日志面板筛选/暂停/导出可用；导出诊断包不含载荷与 token；清空视图不删日志文件。
15. 布局、方案、规则、服务状态在重启后保持；布局文件损坏时回退默认并提示（`WKS-2001`）。
16. UI 原型 `docs/ui-prototype/netlens-ui-platforms.html` v3.0 覆盖主工具栏/筛选/列表页签/18 面板/对话框/服务开关，六端无头浏览器截图核对通过；移动端子集与桌面行为一致（只读面板明确标注）。

### 26.11 与参考软件的差异（有意不复制）

| Fatbeans 行为 | NetLens 决策 | 原因 |
|---|---|---|
| 登录/会员/支付、部分功能 VIP 门槛 | 不做账号体系；全部本地功能免费 | MIT 开源、零商业许可（§22） |
| WebHook 开启后静默禁用拦截/修改/回复/取值全部规则 | 按**域**接管 + UI 明示 + 一键恢复 | 静默全局失效会造成误解与难排查（§26.8） |
| 导出 14 种语言数组格式 | 保留常用（TXT/JSON/CSV/XML/pcap/pcapng/HAR），其余按需 | 体积与维护成本；避免为格式而格式 |
| 内置浏览器比对视图（本地 HTML 模板） | Avalonia 控件 + `Algorithms.Diff` | 无 WebView 依赖、可测试、体积更小 |
| 工具箱含“文件内容搜索/提取” | 保留，但只读、分块、不缓存 | 安全与隐私边界 |
| 代理客户端/多电脑互联 | 已有 Remote/Tunnel（§4.10/§4.12），不做账号配对 | 复用既有能力，避免重复实现 |

### 26.12 UI 原型同步（`docs/ui-prototype/netlens-ui-platforms.html` v3.1）

- 六端（Windows/Linux/macOS/Android/iOS/HarmonyOS）× 四屏（抓包工作台/应用选择器/归属诊断/移动端工具）+ **工作台 19 面板**（桌面左侧分组导航 → 右侧功能坞；移动端「工具」入口 → 全屏面板，只读子集明确标注）。
- 可交互：会话条（切换/新建/保存/导出）与会话管理对话框（切换/改名/删除/导入）、配置中心（8 组页签、脏标记、保存/恢复默认）、主工具栏、筛选栏、列表页签、规则面板、发送器、取值器、统计、比对、工具箱、解码器、日志、服务开关、捕获/代理/二级代理/关于对话框、全局菜单。
- 直达参数：`?platform=windows&page=workspace&panel=composer&dialog=config&cfg=storage&theme=dark`；`dialog=sessions` 直达会话管理；移动端 `panel` 自动落到工具页；`&view=bin` / `&menu=1` / `&find=` / `&note=` 保持 v2.9.1 行为。
- v3.1 布局与交互规则见 §27.1；会话/配置的契约、状态归属与验收见 §27.2–§27.9。
- v3.3：抓包通道扩为 **网卡 / 应用 / Web** 三条并互相隔离（各自包集合、采集态、筛选、当前会话），会话绑定通道、切换只换视图；见 §29。

---

## 27. 工作台布局重排、会话与配置中心（`v3.1` 新增）

> 背景：v3.0（§26）落地 18 面板后，原型评审提出三点：① 面板增至 19 个，右侧「9 列图标页签」在 264 dp 宽度下不可读、不可管理；② 「会话」「设置」只有入口占位，没有界面与闭环；③ 需要核验架构是否覆盖 UI 的全部功能。
>
> 结论：布局改为「左侧分组面板导航 + 会话条 + 右侧标题/内容/页脚功能坞」；会话与配置**不新增存储引擎**，在既有 `SessionService`/`ISessionStore` 与配置目录之上补编排契约；§27.5 的自检矩阵把 UI 的 24 组功能逐项映射到既有层/契约，全部命中，仅补 8 个功能编号（F277–F284）与 1 个事件前缀（`CFG`）。

### 27.1 布局 v3.1：面板可管理性规则

| # | 规则 | 说明 |
|---|---|---|
| L1 | 面板切换的唯一入口是**左侧栏分组列表** | 列表由 `WorkspacePanelDescriptor.Order` + `Group` 生成，按 检查/分析/改写/发送/服务/工具/系统 分组、两列排布、当前面板高亮；不再使用一行图标页签（19 个面板已超出可读宽度） |
| L2 | 右侧功能坞只表达「当前面板」 | 标题（面板名 + 分组标签）+ 内容 + 页脚（序号/总数、采集状态）；不承载切换控件，避免与左栏双入口 |
| L3 | 分组顺序固定、可折叠，**不随能力动态增删分组** | `CollapsedGroups` 记入 `WorkspaceLayoutState`；能力不可用的面板仍在原位，显示“不可用 + 原因”（`WKS-2002`，W6） |
| L4 | 会话身份常驻会话条（顶部） | 会话名 / 状态 / 开始时间 / 包数 / 体积 + 切换/新建/保存/导出四个动作；标题栏只显示会话名与采集状态，不重复动作 |
| L5 | 会话与配置入口固定在左栏底部 | 「会话管理」「配置中心」两项常驻；移动端入口在「工具」页与 Tabbar 扩展项（iOS/HarmonyOS） |
| L6 | 布局重排不改变任何既有命令语义 | 工具栏、筛选、列表、状态栏、对话框的行为与 v3.0 一致；仅移动控件位置 |

### 27.2 会话管理（`NetLens.Kernel.Sessions` + 服务 + 应用 + UI）

```csharp
namespace NetLens.Kernel.Sessions;

public enum SessionState { Draft, Capturing, Closed, Recovered, Corrupted }

public sealed record SessionSummary(
    long Id, string Name, DateTimeOffset StartedAt, DateTimeOffset? EndedAt,
    long PacketCount, long SizeBytes, SessionState State, bool IsCurrent);

public sealed record SessionQuery(string? Keyword, int Skip, int Take, bool CurrentFirst);

public interface ISessionCatalog          // 只读查询：列表/详情/近期
{
    ValueTask<IReadOnlyList<SessionSummary>> ListAsync(SessionQuery query, CancellationToken ct);
    ValueTask<SessionSummary?> GetAsync(long id, CancellationToken ct);
}

public interface ISessionAdminGateway     // 写操作统一出口：新建/重命名/删除/切换
{
    ValueTask<long> CreateAsync(CaptureSessionOptions options, CancellationToken ct);
    ValueTask<Result> RenameAsync(long id, string name, CancellationToken ct);
    ValueTask<Result> DeleteAsync(long id, CancellationToken ct);      // 活动会话拒绝
    ValueTask<Result> SwitchToAsync(long id, CancellationToken ct);    // 停采 → Flush → 排空 → 只读
}
```

| 层 | 新增/扩展项 | 职责 |
|---|---|---|
| 内核 | `NetLens.Kernel.Sessions`（`ISessionCatalog` / `ISessionAdminGateway` / `SessionSummary`） | 会话列表与写操作的只读契约；不暴露 SQL/连接 |
| 服务 | `SessionService`（扩展实现上述两个接口） | 复用既有 `CreateAsync/StartAsync/StopAsync/ImportAsync/ExportArchiveAsync/RecoverAsync`；补 `ListAsync/RenameAsync/DeleteAsync/SwitchToAsync` |
| 应用 | `ManageSessionsUseCase` | 切换（停采→Flush→排空≤2s→置只读）、新建、重命名（去空白/限长/重名拒绝）、删除（软删标记 + 异步清理）、导入导出编排 |
| 应用 | `RenameSessionUseCase` / `DeleteSessionUseCase` | §26.2 已引用的用例在此显式定义；只调 `ISessionAdminGateway` |
| UI | `SessionBarViewModel` / `SessionManagerViewModel` | 会话条身份与动作；管理对话框表格（切换/改名/删除/导出）与导入入口 |
| 存储 | `ISessionStore`（既有） | 列表查询走 `QueryPackets` 聚合；删除写 `deleted_at` 软删列，回收由后台任务完成 |

| # | 规则 | 说明 |
|---|---|---|
| S1 | 同一时刻仅一个 `Capturing` 会话 | 切换/新建必须先停采并 `FlushAsync`，在途包按序提交（§21 顺序保证） |
| S2 | 历史会话**只读** | 追加/改包/发送对非活动会话一律拒绝；UI 明确标注“历史会话只读” |
| S3 | 删除当前活动会话被拒绝 | 返回可操作原因；UI 按钮禁用而不是静默忽略 |
| S4 | 会话名即改即生效，但过校验 | 去首尾空白、≤64 字符、同库唯一；失败保留原值并提示（`APP-2001`） |
| S5 | 导入只做格式归一 | 复用 `PacketImportNormalizer`；版本/许可证不满足时拒绝并保留原数据（`STO-2003`） |
| S6 | 导出遵循配置中心「存储与导出」 | 默认格式/是否含载荷由 `SettingsService` 提供，不在对话框里各写一份 |

### 27.3 配置中心（`NetLens.Kernel.Settings` + 服务 + UI）

```csharp
namespace NetLens.Kernel.Settings;

public enum SettingsSection { Capture, Proxy, LocalServices, Storage, Privacy, Appearance, Shortcuts }

public sealed record SettingsDocument(
    int SchemaVersion,
    IReadOnlyDictionary<SettingsSection, JsonElement> Sections,   // 每节独立版本，可单节迁移
    DateTimeOffset UpdatedAt);

public sealed record SettingViolation(SettingsSection Section, string Path, string Reason);

public interface ISettingsStore            // 读取/原子保存/单节恢复默认
{
    ValueTask<SettingsDocument> LoadAsync(CancellationToken ct);
    ValueTask<Result> SaveAsync(SettingsDocument document, CancellationToken ct);   // 临时文件 + 原子替换 + 备份
    ValueTask<Result> ResetSectionAsync(SettingsSection section, CancellationToken ct);
}

public interface ISettingsValidator        // 保存前校验：端口范围、路径可写、枚举值、互斥项
{
    IReadOnlyList<SettingViolation> Validate(SettingsDocument candidate);
}
```

| 配置分节 | 字段（原型对应） | 单一事实源 / 生效时机 | 归属 |
|---|---|---|---|
| 捕获与解析 | TCP/UDP/HTTP/HTTPS/WS、抓包范围、强制 TCP、捕获数量（F275） | `CaptureConfig`（settings.capture）；**下次启动生效** | 模块 Capture + 服务 |
| 代理与上游 | SOCKS5/HTTP 监听、启用上游、上游地址、跳过列表（F276） | `ProxyConfig`；立即生效（失败回滚原监听） | 模块 Proxy |
| 本地服务 | 代理/API/WebHook/MCP/转发器开关、API/MCP 端口、WebHook 地址（F271） | `RuntimeServiceState`（services.json）；**立即生效**，关闭等待排空 | 服务 LocalService |
| 存储与导出 | 会话目录、单会话上限、默认导出格式、自动保存、是否含载荷 | `StorageSettings`；新会话/新导出生效 | 服务 Storage/Session |
| 隐私与安全 | 脱敏 token/Cookie、遮蔽敏感头、明文水印、崩溃报告、遥测级别 | `PrivacySettings`；立即生效（水印强制，B5） | 服务 Redaction + `ISecretStore` |
| 外观与交互 | 主题、密度、斑马纹、动效 | `AppearanceSettings` + 设计令牌（§23.6）；立即生效 | UI 外壳 |
| 快捷键 | 只读展示 F4–F9 / Ctrl+K / Ctrl+Shift+B / Shift+F10 / Esc | `ShortcutMap`（v3.1 只读，后续版本改键） | UI 外壳 |

| # | 规则 | 说明 |
|---|---|---|
| C1 | **密钥与 settings 分离** | API token、TLS 解密密钥、证书私钥只存 `ISecretStore`；settings 只保存“已生成/已配置”布尔态 |
| C2 | 保存是「候选文档 → 校验 → 原子落盘」 | 校验失败列字段原因，不写半份配置；写失败保留旧文件（`CFG-2001`） |
| C3 | 恢复默认只改**当前分节**的候选值 | 仍需点“保存”才落盘；与原型脏标记行为一致 |
| C4 | 保存粒度必须在 UI 标明 | “下次启动生效”与“立即生效”两类不得混写（避免用户误以为代理端口已切换） |
| C5 | Schema 迁移失败不阻塞启动 | 备份坏文件 → 回退默认 → `CFG-2002` Warn；面板显示“已回退默认” |
| C6 | 面板不得直写 settings 文件 | 只能经 `SettingsShellViewModel` → `SettingsService`；与 R12/R13 同源约束 |

### 27.4 状态与 SSOT 增补（与 §15.1、§26.7 一致）

| 状态 | 单一事实源 | 持久化 | 说明 |
|---|---|---|---|
| 会话目录/名称/状态 | `ISessionStore`（会话表 + `deleted_at`） | 会话库 SQLite | `SessionSummary` 是投影，不是第二事实源 |
| 当前活动会话 | `SessionService`（内存 + `sessions.is_current`） | 会话库 | 重启恢复选最近活动会话，失败回退新建 |
| 配置分节 | `SettingsDocument`（`SettingsService`） | `config/settings.json`（分节 + SchemaVersion） | 原子写；坏文件回退默认 |
| 服务开关/端口 | `RuntimeServiceState` | `config/services.json` | 与 §26.7 同一事实源；配置中心只是另一个入口 |
| 外观偏好 | `AppearanceSettings` | `config/settings.json` → `Appearance` 节 | 令牌生成为只读投影（§23.6） |
| 密钥 | `ISecretStore` | 平台凭据存储 | **不入** settings、不入导出包/诊断包 |

### 27.5 UI 功能 → 架构归属自检矩阵（覆盖核验）

| # | UI 功能组（原型位置） | 归属层 | 契约 / 服务 / VM | 编号 | 结论 |
|---|---|---|---|---|---|
| 1 | 左侧分组面板导航（22 面板 7 组） | 内核 + UI | `IWorkspacePanelRegistry`（`Order/Group`）+ `PanelDockViewModel` | F245 | 覆盖（v3.1 仅换呈现，L1） |
| 2 | 功能坞标题/页脚（面板名 + 分组 + 序号） | UI | `PanelDockViewModel` | F245 | 覆盖（descriptor 字段足够） |
| 3 | 会话条（名称/状态/开始/包数/体积 + 4 动作） | 服务 + UI | `SessionBarViewModel` / `ManageSessionsUseCase` | **F277** | 补齐（§27.2） |
| 4 | 会话管理对话框（切换/改名/删除） | 应用 + UI | `SessionManagerViewModel` / `ISessionAdminGateway` | **F278** | 补齐 |
| 5 | 会话导入/导出（pcap/pcapng/HAR/SAZ） | 应用 + 模块 Storage | `ImportSessionUseCase` / `ExportService` | F279 | 覆盖（复用，加存储设置读取） |
| 6 | 单活动采集会话 / 历史会话只读 | 服务 | `SessionService`（S1/S2） | **F280** | 补齐（约束显式化） |
| 7 | 配置中心骨架（8 页签、脏标记、保存/恢复默认） | 服务 + UI | `SettingsShellViewModel` / `ISettingsStore` / `ISettingsValidator` | **F281** | 补齐（§27.3） |
| 8 | 捕获与解析设置 | 模块 Capture + UI | `CaptureConfigViewModel` | F275 | 覆盖（迁入配置中心） |
| 9 | 代理与上游设置 | 模块 Proxy + UI | `ProxyConfigViewModel` | F276 | 覆盖（迁入配置中心） |
| 10 | 本地服务开关/端口 | 服务 + UI | `LocalServiceViewModel` / `RuntimeServiceState` | F271 | 覆盖（与状态栏同源） |
| 11 | 存储与导出设置 | 服务 Storage + UI | `StorageSettingsViewModel` | **F282** | 补齐（分节视图） |
| 12 | 隐私与安全设置 | 服务 Redaction + UI | `PrivacySettingsViewModel` / `RedactionPipeline` / `ISecretStore` | **F283** | 补齐 |
| 13 | 外观与交互 + 快捷键 | UI 外壳 | `AppearanceSettingsViewModel` / `ShortcutMap` | **F284** | 补齐（令牌只读投影） |
| 14 | 主工具栏 8 按钮 | 应用 + UI | `WorkspaceCommandCatalog` / `WorkspaceShellViewModel` | F246 | 覆盖 |
| 15 | 筛选栏四组 chips + 清空 | 模块 Filtering + UI | `QuickFilterComposer` / `PacketListFilterViewModel` | F248 | 覆盖 |
| 16 | 列表页签（封包列表 / 批量解码） | 服务 + UI | `PacketListViewModel` / `BatchDecodeService` | F247 / F249 | 覆盖 |
| 17 | 包表格 8 列 + 状态列 | 服务 + UI | `PacketListProjectionService` | F247 | 覆盖 |
| 18 | 22 面板内容与规则/发送/工具 | 见 §26.4 | 各面板 VM 与服务 | F250–F274 | 覆盖（v3.0；v3.65 起 22 个面板全部为真实内容：含 4 个规则面板、API / MCP / 更新、AI Provider、WebHook 与转发器） |
| 19 | 状态栏计数 + 4 个服务开关 | UI + 服务 | `WorkspaceShellViewModel` / `LocalServiceViewModel` | F271 | 覆盖 |
| 20 | 捕获/代理/二级代理/关于对话框 | 模块 + UI | `CaptureConfigViewModel` / `ProxyConfigViewModel` | F275 / F276 | 覆盖 |
| 21 | 上下文菜单与字节/文本查看器 | 服务 + 应用 + UI | §24 全套 | F221–F244 | 覆盖 |
| 22 | 快捷键（F4–F9、Ctrl+K、Ctrl+Shift+B、Shift+F10、Esc） | UI + 应用 | `ShortcutMap` / 菜单用例 | F246 / **F284** | 覆盖（展示）/ 补齐（集中声明） |
| 23 | 移动端工具页 + 会话/配置入口 | UI + 服务 | `PanelDockViewModel` / `SessionManagerViewModel` / `SettingsShellViewModel` | F245 / F277–F281 | 覆盖（同一契约，横向页签布局） |
| 24 | 原型直达参数（`?panel=&dialog=&cfg=`） | — | 原型专用，不进入产品 | — | N/A（评审工具） |

> 核验结论：v3.1 新增的界面功能**全部**能落到既有分层；缺口只有 8 项编号（F277–F284）与 1 个事件前缀（`CFG`），均已在本文补齐，未引入新模块/新依赖。

### 27.6 新增功能编号（F277–F284）与评审红线（R18–R19）

| 编号 | 功能 | 层级 | 主要类/组件 | 说明 |
|---|---|---|---|---|
| F277 | 会话目录与会话条（身份/状态/包数/体积 + 切换/新建/保存/导出） | 内核 + 服务 + UI | `SessionSummary` / `ISessionCatalog` / `SessionBarViewModel` / `ManageSessionsUseCase` | 列表为投影；动作路由用例；不直连数据库 |
| F278 | 会话管理对话框（改名/删除/切换/导入导出入口） | 应用 + UI | `SessionManagerViewModel` / `ISessionAdminGateway` / `RenameSessionUseCase` / `DeleteSessionUseCase` | 名称校验与重名拒绝；删除活动会话拒绝 |
| F279 | 会话导入导出（按存储设置选择格式与是否含载荷） | 应用 + 模块 Storage | `ImportSessionUseCase` / `ExportService` / `ExporterRegistry` | 格式受能力与许可证约束（§22）；导入失败保留原数据 |
| F280 | 单活动会话与历史只读约束 | 服务 | `SessionService`（S1/S2） | 切换 = 停采→Flush→排空→只读；追加被拒绝并提示 |
| F281 | 配置中心骨架（分节、脏标记、保存、恢复默认、Schema 迁移） | 内核 + 服务 + UI | `NetLens.Kernel.Settings` / `ISettingsStore` / `ISettingsValidator` / `SettingsShellViewModel` | 原子写 + 备份；密钥不入 settings |
| F282 | 存储与导出设置（目录/上限/自动保存/默认格式/载荷开关） | 服务 + UI | `StorageSettingsViewModel` / `SessionService` / `ExportService` | 上限滚动淘汰最旧包（STO-2004）；目录不可写明确报错 |
| F283 | 隐私与安全设置（脱敏/遮蔽/水印/遥测/崩溃报告） | 服务 + UI | `PrivacySettingsViewModel` / `RedactionPipeline` / `ISecretStore` | 水印强制；诊断包不含 token 与密钥（B5） |
| F284 | 外观与快捷键设置（令牌主题/密度/斑马纹/动效；快捷键集中声明） | UI 外壳 | `AppearanceSettingsViewModel` / `ShortcutMap` | 令牌由 §23.6 生成；v3.1 快捷键只读，改键后续版本 |

| # | 错位 | 正确做法 |
|---|---|---|
| R18 | 会话/配置面板直接读写 SQLite 或 `config/*.json` | 只经 `ISessionCatalog`/`ISessionAdminGateway`/`ISettingsStore`；UI 只持有 ViewModel |
| R19 | 把 API token、TLS 密钥写进 `settings.json` 或导出/诊断包 | 密钥只存 `ISecretStore`；settings 只存“已配置”态；导出与诊断包强制剔除凭据 |

### 27.7 失败、降级与事件码（v3.1）

| 场景 | 策略 | 事件码 | UI |
|---|---|---|---|
| 会话名为空/超长/重名 | 拒绝保存，保留原值 | `APP-2001` | 行内提示 + 输入框回焦 |
| 删除活动会话 | 拒绝 | `APP-2001` | 按钮禁用 + 说明 |
| 切换会话排空超时（>2 s） | 取消切换，恢复原会话 | `STO-2002`（写失败/忙） | 明确“请稍后重试” |
| 导入格式不支持/版本不兼容 | 拒绝并保留原数据 | `STO-2003` | 提示支持格式与最低版本 |
| 配置校验失败（端口越界/路径不可写/互斥项） | 不落盘，列字段原因 | `CFG-2001` | 字段红标 + 页面顶部汇总 |
| 配置 Schema 迁移失败 | 备份坏文件 → 回退默认 | `CFG-2002` | 一次性提示“已回退默认” |
| 密钥读取失败（token/证书） | 服务不启动或降级为只读 | `CFG-3001` | 可操作提示（重新生成/导入证书） |
| 配置保存成功 | 采样 | `CFG-1001` | 页脚“已保存” + toast |
| 恢复默认 | 采样 | `CFG-1002` | 页脚“有未保存修改” |
| 布局/会话/配置面板加载失败 | 占位 + 原因 + 重试 | `WKS-2002` | 不显示空白面板 |

§11.7 事件码前缀新增 `CFG`（内核 Settings + 服务 Settings + UI 配置中心），类别位含义与其他前缀一致。

### 27.8 体积、依赖与性能预算（v3.1 增量）

| 项 | 预算/约束 |
|---|---|
| `NetLens.Kernel.Sessions` / `NetLens.Kernel.Settings` | 各 ≤ 8 KB（记录类型 + 接口，无实现） |
| `SessionService` 扩展（列表/改名/删除/切换） | 复用既有查询，无新增依赖；列表 1,000 会话 P95 ≤ 20 ms（分页 ≤ 200/行） |
| `SettingsService` | 单文件 ≤ 64 KB；加载 P95 ≤ 5 ms；保存 P95 ≤ 10 ms（原子写 + 备份） |
| 配置中心面板首次打开 | ≤ 120 ms（本地文件读取 + 校验，无网络） |
| 会话条刷新 | 每次采集统计变化只更新计数文本，不重排列表（P95 ≤ 2 ms） |
| 依赖 | **不新增**三方依赖；JSON 用 STJ 源生成上下文，文件写用 `File.Replace` 原子替换 |

### 27.9 验收清单（v3.1）

1. 左栏按 7 组列出全部 19 个面板；点击任一面板，功能坞标题、分组标签、页脚序号同步更新，当前项高亮；窗口高度不足时左栏可滚动且不挤压底部「会话管理/配置中心」。
2. 功能坞不再出现一行图标页签；面板切换不丢包选中、筛选条件与列表滚动位置。
3. 会话条显示名称/状态/开始时间/包数/体积；采集状态变化时状态点与文案同步；会话名变更后标题栏与左栏脚注一致。
4. 会话管理对话框列出全部会话（当前项标注）；点击非当前会话完成切换并提示“历史会话只读”；当前会话的删除按钮禁用。
5. 新建会话后计数归零、旧会话保留；改名空串/超长/重名被拒绝且保留原值；删除非活动会话后列表与左栏徽标同步。
6. 导出按当前存储设置的默认格式执行，提示是否含载荷，不含密钥；导入不支持格式时明确提示并保留原数据。
7. 配置中心 8 个页签均可切换；修改任一字段后页脚出现“有未保存修改”；“保存”后变“已保存”并给出生效时机说明。
8. “恢复默认”只重置当前分节候选值，仍显示未保存；保存后字段回到默认值；恢复默认不触碰其他分节。
9. 本地服务页签的开关与状态栏服务开关双向同步；API/MCP 端口冲突时给出可操作错误（`CFG-2001`）。
10. 隐私页签关闭“导出包含载荷”后，导出为仅头与元数据；关闭脱敏只影响显示与导出，不改变抓包；诊断包不含 token 与密钥。
11. 外观页签的主题/密度/斑马纹/动效在保存后按令牌生效（原型只记录选择）；快捷键页签与 F4–F9 实际行为一致。
12. 配置文件损坏或 Schema 迁移失败时启动不阻塞：回退默认 + 备份坏文件 + 一次性提示（`CFG-2002`）。
13. 移动端「工具」页有会话与配置入口；配置页签横向滚动可点；会话切换后页面标题同步；面板子集与桌面行为一致（只读面板明确标注）。
14. UI 原型 `docs/ui-prototype/netlens-ui-platforms.html` v3.1 覆盖上述 1–13，六端无头浏览器截图核对通过，控制台无错误。

---

## 28. 双模式抓包与协议自适应工具箱（`v3.2` 新增）

> 结论：采集入口分「网卡级（Wireshark 式）」与「应用级（进程/PID）」两种，但**共用同一条内核管线**（§21 抓包 → 解码 → 会话），差异只落在 `CaptureSource` 与目标选择器；工具箱改为「通用 + 协议族」两级，协议族以 `PROTO_FAMILIES` 为单一数据源，同时驱动工具箱、功能坞页脚、协议统计/端点/专家面板；UI 原型拆为 HTML 薄壳 + `css/*.css` + `js/**` 分层，零依赖零构建，`file://` 可直接打开。本节新增 F285–F300、红线 R20–R22 与 `NIC`/`TLB` 事件码。

### 28.1 双模式抓包（网卡 / 应用）

> v3.3 起扩展为**三通道**（新增 `web` 代理通道），且三通道运行态互相隔离：本节的双模式表保留为网卡/应用的数据面差异说明，通道模型、切换语义与只读门禁以 §29 为准。

| 维度 | 网卡模式（`nic`） | 应用模式（`app`） |
|---|---|---|
| 目标选择 | 接口（WLAN/以太网/回环/VPN）+ 驱动层 BPF | 目标应用集合（名称/PID/路径，§21 归属诊断） |
| 采集源 | Npcap / WinDivert / Linux AF_PACKET / macOS BPF / Android VpnService TUN | 进程过滤采集：Windows ETW/WinDivert、Linux eBPF/cgroup、macOS Network Extension |
| 过滤 | BPF 表达式（`tcp port 80`、`udp port 53`…），驱动层生效 | 进程/包名/UID 过滤；代理与注入旁路仍按 §21 |
| 高级参数 | 混杂模式、快照长度（snaplen）、内核缓冲、立即模式 | 归属刷新间隔、子进程跟随 |
| 可见范围 | 本机该接口全部流量（含非本进程） | 仅目标进程的出站/入站流量 |
| 典型用途 | 排查链路/ARP/DNS/组播、非 HTTP 协议、异常流量取证 | 定位某个应用的请求，不受其他进程噪声干扰 |

- **共用管线**：模式切换只替换 `ICaptureSource` 实现与目标选择器；解码、会话写入、序号分配、面板投影全部复用（§21 顺序保证不变）。
- **模式与面板可见性**：`PANEL_DEFS[].scope`（`nic`/`app`/缺省 both）+ `panelVisible()` 过滤左栏与移动端工具列表，不另建导航结构。
- **记忆**：`captureMode` 与 `nicId` 属会话级状态；配置中心「默认抓包模式 / 默认混杂」为进程级默认值（F299）。

| 场景 | 策略 | 事件码 | UI |
|---|---|---|---|
| BPF 语法错误 | 拒绝启动采集，保留上一次有效过滤器 | `NIC-2001` | 对话框字段红标 + 语法位置提示 |
| 无权限（未装驱动 / 未提权 / 组策略禁用） | 不静默降级；提示提权或改用应用模式 | `NIC-2002` | 可操作提示（安装 Npcap / 以管理员重启） |
| 采集过程中接口消失（拔网线/VPN 断开） | 标记接口离线，暂停该接口计数，其余继续 | `NIC-2003` | 目标条接口红点 + 提示 |
| 驱动/运行时缺失 | 网卡模式置灰，仅保留应用模式 | `NIC-2004` | 说明与安装入口 |
| 切换接口/应用过滤器成功 | 采样 | `NIC-1001` | toast + 目标条摘要刷新 |

### 28.2 协议自适应工具箱与面板

- **协议族单一数据源**：`PROTO_FAMILIES` 共 10 族（链路/ARP、IP/ICMP、TCP/UDP、DNS、TLS、HTTP、WebSocket、QUIC/HTTP3、RPC、自定义/私有），每族含 `layer/packets/bytes/pct` 展示字段；`protoFamilyOf(pkt)` 由协议栈字符串推断，选中包即定位当前族（`protoFocus` 可手动锁定）。
- **工具箱两级**：`通用`（编码/进制/压缩/时间/正则/随机/查找/提取，与协议无关）+ 协议族（每族 2–5 个专用工具，如 TLS 证书解析/SNI/密码套件/密钥日志、DNS 类型/名称/DoH 标记、TCP 校验和/端口服务/序号/RTT/流跟踪、链路 OUI/VLAN/EtherType/ARP）。
- **新增三类分析面板**：协议分层统计（协议/层/包/字节/占比）、端点统计（端点/协议/包/字节/占比，可按 kind 过滤）、专家信息（级别/协议/包/说明，点击行跳对应包）。
- **零网络约束**：所有工具在**本机**执行，不上传载荷、不发起网络请求；输出只读（`TLB-1001`），非法输入给出原因（`TLB-2001`）。
- **扩展成本**：新增协议族 = `PROTO_FAMILIES` 加一条 + `PROTO_TOOLSETS` 加一组；工具箱 chips、功能坞页脚协议名、协议面板全部自动生效，不改渲染代码。

### 28.3 UI 工程化拆分（HTML/CSS/JS 分离，零构建）

```
docs/ui-prototype/
  netlens-ui-platforms.html       入口薄壳：<link> + 顺序 <script> + 骨架 DOM
  css/  base layout components dialogs mobile viewer capture
  js/
    data/     tokens platforms packets capture protocols panel-data
    core/     packet-bytes context-menu bin-viewer state ui-kit helpers actions render navigation events
    panels/   protocol-panels panel-renderers
    components/ workspace-chrome dialogs
    pages/    desktop mobile spec
```

- **不引入打包器/模块系统**：普通 `<link>`/`<script>` 顺序加载，加载顺序即依赖顺序，保证双击 HTML 也能跑；只允许 `file://` 下无 CORS 的普通脚本。
- **复用契约**：状态 `js/core/state.js` + 字段写回 `FIELD_ROOTS`；小件 `sec()/seg()/dlgRow()/stTag()/ic()`；动作走事件委托 `[data-act]` → `doPanelAction`；面板 = `PANEL_DEFS` 一行 + 渲染函数 + `PANEL_BODY` 注册。
- **顺序陷阱（已修）**：`panel-renderers.js` 顶层的 `PANEL_BODY` 对象字面量在**定义时**求值，因此提供面板函数的 `protocol-panels.js` 必须**先加载**；此类跨文件符号一律以「提供者先于消费者」为序。
- **样式按域切分**：令牌/基础 → 布局 → 组件 → 对话框 → 移动端 → 查看器 → 抓包/协议（`capture.css`），新增组件只允许进对应域文件，禁止回流到 HTML 内联 `<style>`。

### 28.4 新增功能编号（F285–F300）

| 编号 | 功能 | 层级 | 主要类/组件 | 说明 |
|---|---|---|---|---|
| F285 | 抓包模式切换（网卡 / 应用）与目标条 | UI + 应用 | `CaptureModeViewModel` / `CaptureTargetBar` | 只换采集源与目标选择器，管线复用 |
| F286 | 网卡枚举与接口选择（名称/描述/IP/MAC/速率/状态） | 服务 + UI | `INicCatalog` / `NicListViewModel` | 接口消失按 `NIC-2003` 处理 |
| F287 | BPF 过滤器（预设 + 自定义 + 语法校验） | 服务 + 采集 | `IBpfCompiler` / `BpfPresetCatalog` | 驱动层生效；错误拒绝启动（`NIC-2001`） |
| F288 | 接口高级参数（混杂/快照/缓冲/立即模式） | 采集 | `CaptureOptions` | 快照上限受驱动能力约束 |
| F289 | 协议族推断与手动锁定 | 内核（解码投影） | `ProtocolFamilyResolver` / `protoFamilyOf` | 由协议栈推断，失败落「自定义/私有」 |
| F290 | 协议自适应工具箱（通用 + 10 族） | UI + 应用 | `ToolboxViewModel` / `ToolsetCatalog` | 族与工具为数据驱动，新增不改渲染 |
| F291 | 协议工具本地执行与输出 | 应用（Toolbox 模块） | `IToolRunner` / `ToolResult` | 本机执行，零网络（`TLB-1001`） |
| F292 | 协议分层统计面板 | 应用 + UI | `ProtocolHierarchyViewModel` | 占比条复用 `.bar`；统计口径与会话计数一致 |
| F293 | 端点统计面板（按 IP/端口聚合，kind 过滤） | 应用 + UI | `EndpointStatsViewModel` | 点击端点跳转对应包 |
| F294 | 专家信息面板（error/warn/note，跳转定位） | 应用 + UI | `ExpertInfoViewModel` | 规则来源为解码器告警，不新增扫描线程 |
| F295 | 网卡与过滤器面板（接口表 + BPF + 高级参数） | UI | `NicPanelViewModel` | 仅网卡模式可见；与对话框共用字段 |
| F296 | 双模式面板可见性与移动端子集 | UI | `PANEL_DEFS.scope` / `panelVisible()` | 移动端只读子集，网卡面板不下发 |
| F297 | 评审直达参数（`mode/nic/proto/tool/panel/dialog`） | UI | `DeepLinkParser` | 仅原型期使用；非法值忽略并保持默认 |
| F298 | UI 工程化拆分与复用契约（HTML/CSS/JS 分离） | UI 外壳 | 目录分层 + `PANEL_BODY` 注册表 | 零构建、零依赖；顺序即依赖 |
| F299 | 配置中心抓包默认项（默认模式 / 默认混杂） | 服务 + UI | `CaptureSettingsViewModel` | 与 `NIC_CFG` 同源，避免两套真值 |
| F300 | 工具箱零网络与只读输出约束 | 应用（Toolbox） | `ToolRegistry` / 审计日志 | 越界能力（联网/写盘）一律不注册 |

| # | 错位 | 正确做法 |
|---|---|---|
| R20 | 网卡模式在用户态丢弃本应被 BPF 过滤的流量（性能塌陷且行为与 Wireshark 不一致） | 过滤器下沉驱动层（`IBpfCompiler`），用户态只做协议解码 |
| R21 | 为某协议单独写一套工具/统计面板并硬编码进渲染函数 | 协议族必须进 `PROTO_FAMILIES` + `PROTO_TOOLSETS`，由数据驱动渲染 |
| R22 | 工具执行上传载荷、发起网络请求或用远端服务解码 | 一律本机执行、零网络；需要联网能力时单列能力开关并走 B5 评审 |

### 28.5 UI 功能 → 架构归属自检矩阵（`v3.2` 覆盖核验）

| # | UI 功能（原型可点） | 归属层 | 主要契约 | 功能编号 | 结论 |
|---|---|---|---|---|---|
| 1 | 工具栏「网卡 / 应用」分段切换 | UI + 应用 | `CaptureModeViewModel` | **F285** | 覆盖 |
| 2 | 目标条：网卡 chips / 应用 chips | UI | `CaptureTargetBar` | F285 / §21 | 覆盖（已有应用条复用） |
| 3 | 接口表（IP/MAC/速率/在线） | 服务 + UI | `INicCatalog` | **F286** | 覆盖 |
| 4 | BPF 输入 + 预设 chips（全部/HTTP/HTTPS/DNS/TCP/UDP/ARP/ICMP/无 QUIC/子网/主机） | 采集 + UI | `IBpfCompiler` / `BpfPresetCatalog` | **F287** | 覆盖 |
| 5 | 混杂 / 立即 / 快照 / 缓冲 | 采集 | `CaptureOptions` | **F288** | 覆盖 |
| 6 | 工具箱「当前协议」chips + 手动锁定 | UI + 解码投影 | `ProtocolFamilyResolver` | **F289** | 覆盖 |
| 7 | 工具箱「通用 + 协议族」两级 chips | UI + 应用 | `ToolboxViewModel` | **F290** | 覆盖 |
| 8 | 工具输入 → 执行 → 输出（端口/JWT/DNS/ICMP/OUI/套件/QUIC 版本/IPv4/校验和/子网） | 应用（Toolbox） | `IToolRunner` | **F291** | 覆盖 |
| 9 | 协议分层统计（占比条 + 复制 + 跳端点） | 应用 + UI | `ProtocolHierarchyViewModel` | **F292** | 覆盖 |
| 10 | 端点统计（kind 过滤：全部/本机/远端） | 应用 + UI | `EndpointStatsViewModel` | **F293** | 覆盖 |
| 11 | 专家信息（error/warn/note 过滤 + 点击定位） | 应用 + UI | `ExpertInfoViewModel` | **F294** | 覆盖 |
| 12 | 网卡与过滤器面板（网卡表 + 高级参数 + BPF 预设） | UI | `NicPanelViewModel` | **F295** | 覆盖 |
| 13 | 网卡对话框中同一套字段（应用后目标条/页脚同步） | UI + 服务 | `NicPanelViewModel` | F295 / F287 | 覆盖 |
| 14 | 模式切换后面板显隐（网卡面板仅在网卡模式） | UI | `panelVisible()` | **F296** | 覆盖 |
| 15 | 移动端工具页：按模式过滤 + 协议分层入口 | UI | `MobileToolsViewModel` | F296 | 覆盖 |
| 16 | 页脚显示「序号 / 总数 · 网卡 / 应用 · 协议族」 | UI | `DockFooterViewModel` | F289 / F296 | 覆盖 |
| 17 | 配置中心「默认抓包模式 / 默认混杂」 | 服务 + UI | `CaptureSettingsViewModel` | **F299** | 覆盖 |
| 18 | `?mode=nic&nic=eth&proto=tls&tool=cert&panel=toolbox` 直达 | UI | `DeepLinkParser` | **F297** | 覆盖（原型期） |
| 19 | HTML/CSS/JS 分离、零构建、`file://` 可开 | UI 外壳 | 目录分层 + 注册表 | **F298** | 补齐（工程化） |
| 20 | 工具本机执行、不上传、输出只读 | 应用（Toolbox） | `ToolRegistry` 审计 | **F300** | 补齐（约束） |

> 核验结论：v3.2 新增界面功能**全部**能落到既有分层（内核解码投影 / 采集源 / Toolbox 模块 / UI 外壳），未引入新模块边界；缺口只有 16 项功能编号（F285–F300）、3 条红线（R20–R22）与 `NIC`/`TLB` 两个事件前缀，均已在本文补齐。

### 28.6 体积、依赖与性能预算（v3.2 增量）

| 项 | 预算/约束 |
|---|---|
| UI 原型拆分 | css 7 个 + js 23 个 + 入口 ≤ 80 行；单文件 ≤ 1,000 行，便于 review |
| 构建/依赖 | **零构建、零三方依赖**；不得引入打包器、CDN、框架运行时 |
| 协议族扩展 | 新增族只允许改 `PROTO_FAMILIES`/`PROTO_TOOLSETS` 数据，单文件 diff ≤ 40 行 |
| BPF 编译 | 语法校验 ≤ 2 ms（无驱动调用）；非法表达式不进入采集路径 |
| 协议统计面板 | 一次遍历聚合层次/端点/专家，P95 ≤ 15 ms（1e5 包内存视图）；不新增后台线程 |
| 工具执行 | 单次 ≤ 50 ms（本地查表/解码）；超时中止并显示原因（`TLB-2001`），禁止阻塞 UI 线程 > 1 帧 |
| 网卡模式额外开销 | 混杂模式只增流量不增解码成本；快照 > 262144 需显式提示内存占用 |

### 28.7 验收清单（`v3.2`）

1. 工具栏「网卡 / 应用」可切换：网卡模式出现接口 chips 与「网卡：WLAN」，应用模式出现应用 chips 与「应用：N 个」；左栏「网卡与过滤器」仅在网卡模式出现，切回后恢复。
2. 目标条网卡模式显示当前接口 IP/MAC、混杂开关状态与 BPF 摘要；切换接口后摘要与页脚同步。
3. 「网卡与过滤器」面板与 `?dialog=nic` 对话框字段同源：勾选混杂/改快照/选预设后两处显示一致；预设「仅 DNS」令 BPF 变为 `udp port 53`。
4. BPF 非法表达式不启动采集并给出 `NIC-2001` 提示；无权限时提示提权或切换应用模式（`NIC-2002`）。
5. 工具箱顶部「当前协议」随选中包变化；手动锁定后不再跟随；「通用」组保留编码/进制/压缩等与协议无关工具。
6. 协议族工具可执行：端口 443 → 显示 HTTPS/QUIC；空输入提示「请先在输入框填写内容」；非法输入给出具体原因，不抛未捕获异常。
7. 协议分层 / 端点统计 / 专家信息三面板均渲染表格并能跳转对应包；无数据时显示空态而非空白。
8. 移动端「工具」页只列当前模式可用面板，含「协议分层」入口，并在会话区标注采集方式。
9. `?mode=app` 与 `?proto=tls&tool=cert&panel=toolbox` 等直达参数生效，非法值保持默认且不报错。
10. 原型双击 `file://` 可直接打开；拆分后所有 CSS/JS 均被加载，控制台无错误；`node --check` 全量通过。

---

## 29. 三通道抓包隔离与会话绑定（`v3.3` 新增）

> 结论：网卡、应用、Web 三种抓包形态各自是一条**独立通道**（`CaptureChannel`），通道持有自己的包集合、采集开关、筛选条件与当前会话；切换通道只是「换视图指向」，既不停止也不清空其他通道；会话必须绑定到唯一通道，切换会话即切换通道，历史会话一律只读。

### 29.1 为什么需要隔离（问题）

| 现象（双模式版） | 后果 | 本文档的处置 |
|---|---|---|
| 三种抓包需求共用一份包列表与一个采集开关 | 关掉 Web 代理会连带停掉网卡采集；网卡混入代理流量，定位困难 | 每通道独立 `packs` / `capturing` / `filter` / `sessionId` |
| 切模式即清空或重启采集 | 已在分析的包被清掉，无法来回对比 | 切换只换指向，通道状态被保存并可还原 |
| 会话只有名称与计数，没有形态归属 | 「切换到历史会话」后仍在往旧会话追加，数据错乱 | 会话新增 `mode` 与自有 `packs`，历史会话只读 |
| 三种形态的目标不同（接口 / 进程 / 代理监听） | 工具栏与目标条信息互相干扰 | 目标条按通道分支渲染，互不共用字段 |

### 29.2 通道模型（是什么）

| 概念 | 字段/接口 | 说明 |
|---|---|---|
| `CaptureChannel` | `mode`(`nic`\|`app`\|`web`)、`packs`、`capturing`、`filter`、`sessionId` | 一条抓包通道；`packs` 即当前会话的包数组（追加顺序 = 采集顺序） |
| `CaptureForm` | `NIC` / `App` / `Proxy` | 采集源形态：驱动层接口抓包 / 进程定向抓包 / 本地代理 MITM |
| `PACKETS` | 视图指针 | 渲染层唯一读的包集合；由 `loadChannel()` 指向「当前会话的 `packs`」 |
| `SESSIONS[]` | `id`、`name`、`started`、`mode`、`status`、`size`、`packs` | 会话 = 某通道内的一段独立记录；`status` ∈ `active`/`closed`/`dirty` |
| `CHANNELS{}` | 按 `mode` 索引的通道运行态 | 切换时 `state` 与通道态双向同步（§29.4） |

状态归属（SSOT，接 §15.1、§27.4）：

| 状态 | 归属 | 说明 |
|---|---|---|
| 通道采集开关 | `CaptureChannel.capturing` | 三通道各自独立；`state.capturing` 只是当前通道镜像 |
| 筛选条件 | `CaptureChannel.filter` | 按通道独立保存，切换回来仍是该通道的筛选 |
| 当前会话 | `CaptureChannel.sessionId` | 每条通道各有一个「当前会话」 |
| 包数据 | `Session.packs` | 通道间、会话间**不共享数组引用** |
| 采集目标 | 网卡 `NIC_CFG` / 应用 `selectedApps` / Web `WEB_CFG` | 目标条按 `mode` 分支，互不覆盖 |

### 29.3 隔离不变量（CH1–CH8）

| 编号 | 不变量 | 校验点 |
|---|---|---|
| CH1 | 任一时刻只有一条通道是「当前通道」，`PACKETS` 必等于该通道当前会话的 `packs` | 切换后断言引用相等 |
| CH2 | 切换通道不停止、不清空任何通道的采集与数据 | 切走后原通道 `capturing` 与包数不变 |
| CH3 | 启动/停止/清空/重新开始只作用于当前通道 | 动作入口只改 `CHANNELS[state.captureMode]` |
| CH4 | 通道之间的 `packs` 不共享引用（克隆或独立数组） | 数组身份断言 |
| CH5 | 历史会话（`closed`/`dirty`）只读：禁止启停、清空、重启、改包 | `readonlySession()` 在动作入口统一拦截 |
| CH6 | 只读视图上的「已停止」不得回写覆盖通道真实采集态 | `saveChannel()` 对只读会话跳过 `capturing` 回写 |
| CH7 | 会话必须绑定唯一通道，切换会话即切换通道与数据 | `loadChannel(session.mode, session.id)` |
| CH8 | 每条通道的「当前会话」不可删除（避免通道指向悬空） | 删除前比对 `CHANNELS[mode].sessionId` |

### 29.4 切换语义（怎么用）

```
saveChannel():                                  # 离开前回写
  c = CHANNELS[state.captureMode]
  if not readonlySession(): c.capturing = state.capturing   # CH6
  c.filter = state.filter
  c.sessionId = state.sessionId

loadChannel(mode, sessionId?):                  # 切换/直达
  saveChannel()                                 # 先保存旧通道
  state.captureMode = mode
  if sessionId: CHANNELS[mode].sessionId = sessionId
  s = activeSessionOf(mode)                     # 会话自带 packs
  state.sessionId, state.filter = s.id, CHANNELS[mode].filter
  state.capturing = CHANNELS[mode].capturing and s.status == 'active'
  PACKETS = s.packs                             # 只换指向（CH1/CH4）
  state.detailId / state.detailOpen / state.batchSel 重置，关闭菜单与字节查看器
```

- 用户入口：工具栏三段「网卡 · 应用 · Web」→ `cap-mode`；会话条「切换」→ 会话管理对话框行 → `sess-switch`；直达参数 `?mode=web`、`?sess=3`。
- 新建会话（`sess-new`）：只落在当前通道；同通道原活动会话转为 `closed`（数据保留、转只读），新会话立即进入采集。
- 正式实现映射：`CaptureChannel` → `CaptureService` 的多个 `ICaptureSession` 句柄 + `SessionService` 的会话表；只读门禁放在应用层用例入口（`CaptureControlUseCase`），内核只负责拒绝非法状态迁移。

### 29.5 会话与只读门禁（会话绑定通道）

| 场景 | 允许 | 禁止 | 提示/事件码 |
|---|---|---|---|
| 活动会话 | 启停、清空、重新开始、改包、导出 | — | — |
| 历史会话（`closed`/`dirty`） | 查看、筛选、导出、改名、新建会话 | 启停、清空、重启、改包 | `SES-3001`：历史会话只读 |
| 通道当前会话 | 全部（同活动会话） | 删除 | `SES-3002`：当前会话不可删除 |
| 新建会话 | 在任意通道新建（新会话属该通道） | 影响其他通道会话 | — |

会话管理对话框 = 通道总览（各通道会话数 + 采集态）+ 会话表（新增「通道」列、只读标记）+ 当前会话改名；表尾说明「切换会话会同时切换抓包通道」。

### 29.6 三通道数据面差异

| 维度 | 网卡（`nic`） | 应用（`app`） | Web（`web`） |
|---|---|---|---|
| 采集源 | Npcap / WinDivert / AF_PACKET / BPF / VpnService | 进程/PID 定向 + 5 元组归属（§21） | 本地代理（默认 `127.0.0.1:8888`）MITM |
| 目标条 | 接口 chips + IP/MAC + 混杂 + BPF | 应用 chips + 归属比例 | 监听地址 + HTTPS 解密开关 + CA + 上游/作用域 |
| 能看到什么 | 接口上全部流量（含非 HTTP） | 所选进程的流量 | 只看到经代理的流量；未解密只剩 CONNECT 隧道元数据 |
| URL 形态 | `www.google.com/gen_204`（Host + Path） | 同网卡 | `https://host/path`、`wss://host/stream`、`CONNECT host:443（未解密）` |
| 协议列 | TCP/UDP/TLS/QUIC/HTTP… | 同网卡 | HTTP/1.1、HTTP/2、WebSocket、TLS（隧道） |
| 解密 | 需密钥/服务端配合（§24 B5） | 同网卡 | 代理侧可解，需 CA 已信任（`WEB_CFG.httpsDecrypt`） |
| 互不影响 | 独占包集合与采集开关 | 独占包集合与采集开关 | 独占包集合与采集开关 |

### 29.6.1 TCP 序列表视图（`v3.137`，原型 v3.22）

> 序列表是「协议树解析结果」的表格视图（§23 协议树 / §24.1 包详情），不是第二套 TCP 重组实现；原型里的确定性模拟只作演示（`docs/ui-spec/prototype-vs-src.md` `MOCK-11`）。

| 项 | 契约 |
|---|---|
| 入口 | 包详情、右坞面板、移动端详情抽屉随详情区块展示；网卡底部面板右侧「字节 / 序列表」两页签（`nic-inspect-pane`，默认「字节」） |
| 列 | # / 包 / 相对 Seq / 相对 Ack / 载荷 / 窗口 / 标志 / 标记；最多展示当前流 24 行并让当前包居中，摘要给出总行数与重传 / 乱序 / 补缺口 / 零窗口 / 窗口更新计数 |
| 数据来源 | 真实 `seq` / `ack` / `win` / `flags` 取自协议树解析结果（§23）；重传 / 乱序 / 缺口由 `TcpReassembler` 判定；**不得**照搬原型 `js/data/tcp-seq.js` 的相对序号与哈希规则 |
| 空态 | 非 TCP（UDP / QUIC / ARP / ICMP 等）显示「当前包不是 TCP 报文（协议）：无 TCP 序列号」 |
| 交互 | 行点击走 `select-packet` 选中对应包，当前包所在行高亮；切换选中包只移动高亮，不改列表顺序与包序号（§29.3） |
| 演示约定 | 原型种子含双向流（客户端 → 服务端 + 服务端回程）；演示控制条（暂停 / 单步 / 倍速 / 重置会话）是非产品 UI，不得作为客户端需求（`MOCK-11`） |

### 29.7 失败、降级与事件码

| 事件码 | 触发 | 处置 |
|---|---|---|
| `CH-3001` | 切换通道时目标通道状态缺失 | 回退到该通道默认会话，不阻塞切换 |
| `CH-3002` | 通道包集合读取失败（存储损坏） | 通道标记只读并提示重建会话，其他通道不受影响 |
| `SES-3001` | 对历史会话发起写操作 | 拒绝并提示「历史会话只读：请先新建会话」 |
| `SES-3002` | 删除通道当前会话 | 拒绝并提示先切换会话 |
| `WEB-3001` | HTTPS 解密开启但 CA 未信任 | 不解密，仅显示 CONNECT 元数据；提示安装/信任 CA |
| `WEB-3002` | 代理端口被占用 | 不启动 Web 通道采集，其余通道照常 |

### 29.8 UI 原型同步（`docs/ui-prototype/netlens-ui-platforms.html` v3.6）

- 默认 **单窗工作台 + 一页一通道**：左侧导航 = 抓包工作台（网卡）/ 应用抓包 / Web 抓包 / 归属诊断，见 §29.10（v3.4 的三窗口并排已废止）。

- 工具栏三段「网卡 · 应用 · Web」各带**通道状态点**（当前通道取实时态，其余取各自通道态）；会话条显示「所属通道 + 只读」。
- 目标条三分支：网卡接口 chips / 应用 chips / Web 代理（监听、HTTPS 解密开关、CA、上游与作用域）。
- 会话管理对话框：通道总览行 + 「通道」列 + 只读标记 + 通道当前会话禁用删除；`?mode=web`、`?sess=3` 可直达。
- 状态栏常显 `网卡 采集中 · 应用 已停 · Web 采集中`，直观体现「互不影响」。
- 自检：`node docs/ui-prototype/tests/channels.check.js`（加载真实 data 层，断言 CH1–CH7）；`node --check` 全量脚本。

### 29.9 验收清单（`v3.3`）

1. 点「Web」→ 目标条出现「Web 代理 / HTTPS 解密 开」，列表只剩代理流量（URL 带 scheme）；点「网卡」→ 接口 chips 与 12 条网卡包原样恢复。
2. 在 Web 通道点「停止」→ 切回网卡仍是「采集中」，状态栏显示 `网卡 采集中 · 应用 已停 · Web 已停`。
3. 应用通道默认停止且只含目标应用的包；三通道包数互不相等、互不追加。
4. 会话管理：表头含「通道」，历史会话带「只读」且启停/清空按钮禁用；点击跨通道会话后模式跟随变化。
5. 新建会话只出现在当前通道，同通道原会话转只读；通道当前会话的「删除」不可用。
6. 只读会话下启动/停止/清空/重启均被拒绝并提示 `SES-3001`，且不会把通道采集态写成「已停止」。
7. `?mode=web`、`?sess=3` 直达后包列表、会话条、工具栏高亮三者一致。
8. `node tests/channels.check.js` 全绿；`file://` 直开无控制台错误。

### 29.10 一页一通道导航与工具二级菜单（`v3.5`，取代 `v3.4` 三窗口并排）

> 结论（`v3.5` 取代 `v3.4` 的三窗口并排）：**导航即通道**——左侧只留三个抓包页（工作台 = 网卡、应用 = 应用、Web = Web），一页一条通道；原左栏 23 个面板收进菜单栏的二级菜单，点选后进右侧功能坞。理由：并排三窗在窄窗口下信息密度过高、且与「面板/筛选/详情」争夺横向空间，违反「UI 尽量简单」的诉求。

| 概念 | 实现（原型 / 正式） | 说明 |
|---|---|---|
| 页面 ↔ 通道 | `PAGE_CHANNEL` + `pageOfChannel()` | `workspace→nic`、`apps→app`、`web→web`；`setPage()` 内即 `loadChannel(该页通道)` |
| 导航 | `renderSide()` 三个 `.side-item` + 诊断 | 每项带本通道状态点（采集/停止）；面板按钮不再常驻左栏 |
| 面板入口 | `renderMenuBar()` + `renderToolMenus()` | `PANEL_GROUPS` 逐组一个下拉，`panelVisible()` 过滤当前通道不可用项；`state.menuGroup` 只允许一组展开 |
| 选中面板 | `panel` 动作 → `state.dockPanel` | 选完自动收起菜单；通道切换后若面板对当前通道不可用则回落（网卡页回 `nic`，其余回 `detail`） |
| 应用选择器 | `state.appPicker` + `open-picker` | 选择器并入应用抓包页（模态叠层），关闭后仍在应用页；`applyApps()` 生效后留在应用页看包 |
| 直达 | `?page=web` / `?mode=web` / `?sess=3` | 带 `mode`/`sess` 时页面跟随通道；`?layout=` 随并排窗口一并废弃 |

不变量（`v3.5`，替代 CH9–CH13）：

| 编号 | 不变量 |
|---|---|
| CH14 | 切页只改「当前通道视图」，不得改写其他通道的 `packs`、`capturing`、`sessionId` |
| CH15 | 菜单只列当前通道可用的面板（`panelVisible`），选中后的面板必须与当前通道兼容 |
| CH16 | 应用选择器只在应用页内叠开，关闭/生效都不离开应用页，也不改会话只读性 |
| CH17 | 工具栏启停/清空/重新开始仍只作用于当前页通道，历史会话只读门禁不变（SES-3001） |

正式实现：页面即 `WindowScope` 的绑定载体（§28.3），一个页面订阅一条 `IWindowFeed`；菜单栏按 `PanelDescriptor.group` 生成（§26.3 面板注册），新增面板无需改 UI 代码。

验收（`v3.5`）：

1. 左侧只有「抓包工作台 / 应用抓包 / Web 抓包 / 归属诊断」+ 会话管理/配置中心，没有面板按钮列表。
2. 三页切换分别显示 12 / 9 / 6 条包，状态栏与左侧状态点跟随当前页通道，其他通道采集态不变。
3. 菜单栏「检查 / 分析 / 改写 / 发送 / 服务 / 工具 / 系统」可展开，选中项进入右侧功能坞并自动收起菜单；Esc 与点空白处同样收起。
4. 应用页「选择应用…」打开选择器，关闭后仍在应用页；「开始定向抓包」后仍留在应用页并只看所选应用的包。
5. `?page=web`、`?mode=app`、`?sess=3` 直达后导航高亮、通道、包列表三者一致。

### 29.11 通道工具目录（`v3.6`，取代 v3.5 的单一 23 面板表）

> 结论：三通道的分析对象不同——网卡是帧与流、应用是进程的字节流、Web 是 HTTP/WS 事务，共用一套面板必然退化成「只有 HTTP 相关」。因此面板注册按通道分目录，但**分组标签统一**（分类管理 / 分析 / 改写 / 发送 / 服务 / 工具），学习成本只付一次。参考 Wireshark / easytshark、FatbeansCreater、Reqable + Fatbeans 的功能面，而非照搬其菜单树。

| 分组 | 网卡（Wireshark / easytshark，23） | 应用（FatbeansCreater，25） | Web（Reqable + Fatbeans，23） |
|---|---|---|---|
| 三通道共用 | 详情、封包（分类管理）；工具箱、运行日志（工具） | 同左 | 同左 |
| 分类管理 | 协议分层、端点统计、会话与流、名称解析 | 应用与进程、列表过滤、应用流量 | 会话分类、过滤器、WS/SSE 流 |
| 分析 | 专家信息、吞吐与 IO、协议分布、追踪流 | 取值器、封包比对、专家信息、时序与耗时 | 时间线与瀑布、状态与耗时、请求比对、取值器 |
| 改写 | 编辑封包、去重与标注 | 拦截器、修改器、回复器、重定向 | 断点、重写规则、Mock 回复、重定向 |
| 发送 | 构造发送、批量重放 | 封包发送、HTTP 发送器、发送方案 | HTTP 发送/API 测试、集合与环境 |
| 服务 | 网卡与过滤器、地址与地理库、证书与解密、存储与导出 | 转发器、二级代理、WebHook、AI-MCP、API 与中控 | Mock 服务器、上游与代理、证书与 HTTPS、转发器 |
| 工具 | 解码器、文件与命令行、插件与脚本 | 编解码插件、打包与授权 | 导入导出、代码生成 |

| 概念 | 实现（原型 / 正式） | 说明 |
|---|---|---|
| 归属 | `PANEL_DEFS[].ch` | `all` = 三通道共用；其余只在所属通道的菜单出现，`panelVisible()` 判据只有这一条 |
| 复用 | `PANEL_DEFS[].body` | 同一渲染函数挂不同标题/分组（Web「断点」= 应用「拦截器」`panelIntercept`），避免复制 |
| 可见性与计数 | `channelPanels()` | 菜单与功能坞脚标同用一份，不两处各算一次 |
| 新面板 | `PANEL_SPECS[id] = {tag,intro,cols,rows,note,acts}` | `specPanel()` 统一输出 `.dp-title/.dp-hint/.tiny-table/.note-strip/.dp-actions` |
| 渲染顺序 | `PANEL_BODY[body‖id]` → `PANEL_SPECS` → 兜底提示 | 旧面板不动，新面板只写描述符（旧实现保留，删除另行评估） |
| 分组 | `PANEL_GROUPS`（固定六段） | 菜单栏逐组一个下拉，`state.menuGroup` 只允许一组展开 |

正式实现：`ch` 对应 `PanelDescriptor.ChannelScope`（`Nic`/`App`/`Web`/`All`），`panelVisible` 即 §26.3 面板注册的能力门控；`PANEL_SPECS` 对应声明式面板清单（只描述内容，渲染在 UI 层），AOT 友好、无反射。

不变量（`v3.6`）：

| 编号 | 不变量 |
|---|---|
| CH18 | 新增面板只能加描述符（`PANEL_DEFS` 一行 + `PANEL_SPECS` 一条），禁止复制 HTML/渲染函数；每个 def 必须有旧渲染函数或 spec，否则自检失败 |
| CH19 | 菜单只列当前通道面板，通道间不共享面板状态；新增分组须先在 `PANEL_GROUPS` 登记（否则第 8 节自检报「六分组缺失」） |

验收（`v3.6`）：

1. 网卡页六组菜单含「会话与流 / 追踪流 / 编辑封包 / 批量重放 / 插件与脚本」；应用页含「拦截器 / 修改器 / 回复器 / 发送方案 / 编解码插件」；Web 页含「断点 / 重写规则 / Mock 服务器 / 集合与环境 / 代码生成」。
2. 任选菜单项 → 右侧功能坞标题 = 面板标题 + 分组名，内容非空且不出现「面板未实现」。
3. 三通道菜单项集合互不相同（共用 4 项除外）；切页后其他通道的采集态、会话、筛选不变。
4. 菜单栏右侧显示本通道参考来源（Wireshark/easytshark、FatbeansCreater、Reqable + Fatbeans）。
5. `node tests/channels.check.js` 全绿；`node --check` 24 个脚本通过；`file://` 直开无控制台报错。

### 29.12 网卡工作台 easytshark 式四视图（`v3.7`）

> 结论：网卡通道的分析对象是**帧与流**，不是 HTTP 事务。旧网卡页沿用「应用 / 方法 / URL / 状态」列，等于把 Web 代理的模型套在驱动层抓包上——列对不上信息，用户只能靠右侧详情反推。因此网卡页的列表区改为 easytshark 的四视图，HTTP 事务列只保留在应用页与 Web 页。

| 视图（`state.nicView`） | 子标签（`state.nicTab`） | 列 |
|---|---|---|
| 数据包 `packet` | 全部数据包 / ARP / ICMP / ICMPv6 / TCP / UDP / DNS / HTTP / TLS / SSH（带计数） | 时间 · 源 IP + 国家徽标 · 归属地 · 源端口 · 目的 IP + 徽标 · 归属地 · 目的端口 · 协议 Tag · 大小 · 信息 · 操作（「会话」跳到相关会话） |
| 通信会话 `flow` | 全部会话 / TCP / UDP / DNS / HTTP / TLS / SSH | 端点 1 · 端点 2 · 进程 · 应用协议（+ 传输层） · 开始 · 持续 · 包 / 字节 · 域名信息 |
| 统计分析 `stats` | IP 统计 / 协议统计 / 国家统计 | 排名 · 对象 · 包数 · 字节 · 占比（按字节，含占比条） |
| 进程分析 `process` | — | 进程 · 可执行文件路径 · 包数 · 字节 · 会话数 · 应用协议 Tag + 归属证据说明 |

| 概念 | 实现（原型 / 正式） | 说明 |
|---|---|---|
| 分类 | `nicCatsOf(p)` → `nicFilterCats(list, cat)` | 一个包可属多类（TLS 包同时在 TCP 与 TLS）；mDNS 归入 DNS；只影响显示，**不丢包、不改序号** |
| 会话聚合 | `flowKey(p)` + `nicFlows(list)` | 键 = 传输层 + 排序后的端点对（不分方向）；聚合出开始 / 持续 / 包 / 字节 / 域名 / 所属分类 |
| 统计 | `nicStats(dim, list)` | `ip`=源 IP、`protocol`=最具体的应用协议、`country`=对端国家；占比按**字节**算，合计恒等于全量 |
| 进程 | `nicProcesses(list)` + `procPath(id)` | 进程归属取 §21 的 PID / 套接字证据；无证据归「未知」，路径用于核对目标进程 |
| 归属地 | `ipMeta(ip)`（原型常量表）→ `TrafficAnalysis.GeoOf` + `GeoIpDatabase` | 正式实现为内置离线 IPv4 归属库（`NetLens.Modules.Knowledge.Geo`，格式 NLG2，数据源 ip2region v4 xdb / Apache-2.0 或 iptoasn-country CSV，554093 条区间 / 240 码 / 58873 条地点串，gzip 1.9 MB 嵌入）：回环 / 私有 / 组播 / 链路本地本地判定，公网 IPv4 显示两位国家码 + 中文国名 + 地点（`省 · 市 · 运营商`，如 `CN/中国/杭州 · 阿里`）并缓存；地点串为空退回国家名；IPv6 公网与未收录地址按 NIC-3001 显示「未知 / ??」，不阻塞列表 |
| 页面 | `renderNicWs()`（`renderWsDesktop()` 在 `captureMode==='nic'` 时分流） | 视图条 + 子标签 + 按视图切表格，右侧功能坞与六分组菜单不变 |
| 动作 | `nic-view` / `nic-tab` / `nic-flow-open` / `nic-flow-pick` | 切视图重置子标签；「会话」跳转并高亮该会话；会话行点击把详情面板切到该会话首包 |

> 布局（`v3.12`）：左侧分组导航 `NIC_NAV`（数据包 / 通信会话 / 进程分析 / 统计分析）替代顶部视图条 + 子标签；数据包面板自上而下为 过滤表达式条 → 表格 → 分页条 → 协议解析树 + Hex/ASCII 字节面板（可收起）；状态栏显示数据包总数 / 总字节数 / 显示 / 网卡；右侧功能坞为可收起抽屉（`state.dockOpen`），工具栏「工具」或菜单选面板展开。
> 布局（`v3.13`）：左侧导航收为 64 px 图标轨，会话与目标摘要合并进单行 42 px 顶栏；左侧网卡列表标题行与顶栏均带隐藏图标，隐藏后收成 34 px 细轨（展开图标 + 数量徽标，表格区宽 746 → 940）；主工具栏只留采集动作与右侧六组面板菜单（弹层 `position:fixed`，不被工具栏横向滚动裁剪）。

不变量（`v3.7`）：

| 编号 | 不变量 |
|---|---|
| CH20 | 分类 / 会话 / 统计 / 进程全部是**纯函数派生**（`js/data/nic-analysis.js`），不缓存第二份包状态；入参即 `PACKETS` 或 `workPkts()`，切通道后自然失效 |
| CH21 | 网卡页不得出现 HTTP 事务专属列（应用 / 方法 / URL / 状态）；这些列只属于应用页与 Web 页 |
| CH22 | 任何分类/过滤只影响显示：包数、序号、迟到标记不因切换视图或子标签改变 |

失败与降级（`v3.7`）：

| 事件码 | 触发 | 处置 |
|---|---|---|
| `NIC-3001` | 地理库缺失或 IP 未收录 | 归属地显示「未知」，国家徽标显示 `??`；统计退回按 IP 归类，不阻塞列表 |
| `NIC-3002` | 会话聚合键冲突（同端点对同传输层的多段会话） | 合并为一条会话并保留包序号数组；需要分段时由正式实现的 `CaptureSequencer` 会话边界（FIN/RST/超时）重切 |

验收（`v3.7`）：

1. 抓包工作台默认显示「数据包」视图，列为时间 / 源 IP / 归属地 / 源端口 / 目的 IP / 归属地 / 目的端口 / 协议 / 大小 / 信息 / 操作；带国家码色块与协议 Tag。
2. 子标签显示各类别计数；点「ARP / ICMP」等当前会话没有的类别时显示空态提示，不报错、不丢包。
3. 「通信会话」把 12 条种子包聚合为 11 条会话；点数据包行的「会话」跳到会话视图并高亮对应行，右侧功能坞同步切到该会话首包。
4. 「统计分析」三个维度都有数据，协议统计的包数合计 = 全量包数，占比条与百分比一致。
5. 「进程分析」每个进程至少 1 条会话，可执行文件路径完整显示（超长省略 + `title` 全路径）。
6. 网卡页筛选栏不含「方法」维度；切到应用 / Web 页后 HTTP 事务列与「方法」筛选照常出现。
7. `node tests/channels.check.js` 全绿（含第 9 节网卡分析断言）；`node --check` 25 个脚本通过；浏览器实测四视图切换无控制台报错。
8. （`v3.107`）视图栏右侧显示最近 60 秒流量趋势条（每秒一柱，柱高按该秒字节数归一峰值；右侧读数带当前「N 包/s · 速率」，悬停提示峰值）；数据包 / 会话表点击表头按「升序 → 降序 → 取消」排序（表头显示 ▲ / ▼），仅视图排序、不改数据与序号。
9. （`v3.108`）通道页 / 会话管理包表 / Web 事务行右键弹出上下文菜单；清空后工具栏显示「已捕获 0 · 已显示 0」；会话管理进入即刷新会话列表，搜索结果点击联动详情坞；非通道页页脚通道标签沿用最近一次抓包通道；改包对话框在应用 / 代理会话封包后提示回抓不命中原因。
10. （`v3.109`）网卡页目标条为两行摘要 +「隐藏列表 / 显示列表」开关，接口选择在左侧列表（多选至少保留 1 张、已选置顶）；数据包 / 会话 / 统计 / 进程表头右缘可拖拽调列宽（双击恢复默认），超宽时列表横向滚动且重渲染保持滚动位置。
11. （`v3.110`）抓包工作台数据包 / 会话 / 统计 / 进程列表在容器宽度不足时显示 12 px 横向滚动条，可拖滚动条、按住表头 / 行拖动平移或滚轮横滑，滚动位置在重渲染后保持；功能坞 / 弹窗 / 微信 / 移动端面板内表格按内容展开不被省略截断，超出时由所在面板横向滑动；目标条 / 会话条 / 状态栏 / 工具条 / 视图条在窄窗口下可横向滑动。
12. （`v3.111`）网卡工作台采用 easytshark 布局：左侧分组导航（数据包 / 通信会话 / 进程分析 / 统计分析，带计数）替代顶部视图条与子标签；数据包面板顶部为过滤表达式 +「查找」+ 快捷表达式 chips，表列为 序号 / 时间 / 源 IP / 源归属地 / 源端口 / 目的 IP / 目的归属地 / 目的端口 / 协议 / 长度 / 信息 / 操作，表下分页条显示 共 N 条 · 页码 · 每页条数，底部协议解析树 + Hex/ASCII 字节面板可收起；状态栏显示 数据包总数 / 总字节数 / 显示 / 网卡；右侧功能坞为可收起抽屉。
13. （`v3.112`）网卡页左侧导航为 64 px 图标轨（7 项，当前页高亮 + 通道采集点），顶栏为单行 42 px（会话 + 目标摘要 + 捕获过滤 / 列表隐藏 / 配置图标）；左侧网卡列表可经顶栏或列表头图标隐藏为 34 px 细轨（展开图标 + 数量徽标，点击恢复）；主工具栏精简为 开始抓包 / 停止抓包 / 分析文件 / 保存 / 捕获过滤… / 断点 + 右侧六组面板菜单（弹层不被裁剪）。
14. （`v3.118`）桌面网卡数据包表为 12 列 序号 / 时间 / 源 IP / 源归属地 / 源端口 / 目的 IP / 目的归属地 / 目的端口 / 协议 / 长度 / 信息 / 操作；点行尾「会话」切到通信会话视图「全部」分类并选中高亮该会话行、底部详情面板切到该会话首包；手动切换视图 / 分类清除高亮。
15. （`v3.119`）网卡数据包表归属地列对公网 IPv4 显示离线国家库结果（国家码徽标 + 中文国名，如 `CN 中国`、`US 美国`、`SG 新加坡`；中国香港 / 中国澳门 / 中国台湾按全称显示），悬停给出「国家 · 归属地」（相同时不重复）；局域网 / 回环 / 组播与 IPv6 / 未收录地址维持原分类；国家统计按真实国家聚合（如 中国（CN））。
16. （`v3.120`）**包详情改为独立窗口**：网卡通道页与会话管理页不再内嵌详情坞，详情统一在 `PacketDetailWindow`（1180×800、居中于主窗口、可缩到 640×420）查看——工具栏 / 包列表头「包详情」按钮与包行右键「查看详情」（协议树）/「查看二进制与文本…」（字节视图）是唯一入口，双击不打开；关闭窗口只隐藏（保留当前包与滚动位置），主窗口关闭时才真正销毁。应用 / Web 工作台的详情坞与面板工作台 `detail` / `packet` 面板仍为内嵌形态。**启动记忆**：记忆「会话 + 包 + 详情窗口是否打开」（`%LOCALAPPDATA%\NetLens\ui-detail.txt`，`会话ID|包ID|开`），选包 / 开窗 / 关窗都写入（关窗写 `0`），下次启动读到「开」即自动切到会话管理页并重开该包详情；会话或包已不存在时静默跳过，脏值当作无记忆。

### 29.13 应用 / Web 工作台视图（`v3.8`）

> 结论：应用通道与 Web 通道虽然都是 HTTP 事务，但**判断依据不同**——应用看「哪个进程发的」（FatbeansCreater 的进程归属 + 拦截改写），Web 看「发往哪个域名、有没有解密」（Reqable 的域名会话 + 断点）。所以两页共用四视图骨架和同一份分析函数，只换聚合维度、列与标签词。

| 页面 | 视图 | 子标签 | 列 |
|---|---|---|---|
| 应用抓包 `app` | 请求列表 `req` | 全部请求 / HTTP / HTTPS / WebSocket / 已拦截 / 已修改 | 时间 · 进程 · 方法 · 协议 · 主机 · 路径 · 状态 · 大小 · 归属 |
| | 应用会话 `group` | 全部应用 / 运行中 / 其他应用 | 应用 · 运行态 · 请求数 · 主机数 · 流量 · 协议 · 归属 · 首末时间 |
| | 统计分析 `stats` | 应用 / 域名 / 处理结果 / 协议 | 排名 · 对象 · 请求数 · 字节 · 占比（按请求数） |
| | 拦截改写 `block` | — | 时间 · 进程 · 方法 · 地址 · 处理结果 · 大小 |
| Web 抓包 `web` | 请求列表 `req` | 全部请求 / HTTP/1.1 / HTTP/2 / WebSocket / 隧道 / 已拦截 | 时间 · 方法 · 协议 · 域名 · 路径 · 状态 · 大小 · 加密 |
| | 域名会话 `group` | 全部域名 / 已解密 / 隧道 | 域名 · 请求数 · 协议 · 流量 · 处理结果 · 加密 · 首末时间 |
| | 统计分析 `stats` | 域名 / 处理结果 / 方法 / 协议 | 排名 · 对象 · 请求数 · 字节 · 占比（按请求数） |
| | 断点改写 `block` | — | 时间 · 进程 · 方法 · 地址 · 处理结果 · 大小 |

| 概念 | 实现（原型 / 正式） | 说明 |
|---|---|---|
| 主机 / 路径拆分 | `pktHost(p)` / `pktPath(p)` | 应用通道多为 `host/path`，裸 `IP:Port` 去端口后入主机列、路径给 `/`；Web 通道带 scheme，路径保留查询串 |
| 加密状态 | `txnCrypto(p)` | `https/wss` → 已解密；`CONNECT` → 隧道；`http` → 明文。未解密请求**不伪造方法 / 路径**（CH25） |
| 请求分类 | `txnCats(p)` + `txnFilter(mode, list, cat)` | 一请求可命中多类（HTTP/2 同时属 `http` 与 `http2`）；拦截 / 已修改按 `status` 归类 |
| 会话聚合 | `txnGroups(mode, list)` | 应用按进程、Web 按域名；产出请求数 / 流量 / 协议集 / 状态分布 / 归属质量（`bestOwner`）/ 加密态 / 首末时间 |
| 统计 | `txnStats(dim, list)` | `app` / `host` / `status` / `proto` / `method`；占比按**请求数**，合计恒等于全量 |
| 改写队列 | `txnBlock(list)` | 只留非「放行」事务（已拦截 / 已修改 / 已发送），对应 Fatbeans 的拦截路径与 Reqable 的断点路径 |
| 页面 | `renderTxnWs(mode)`（`renderWsDesktop()` 在 `app`/`web` 时分流） | 视图条 + 子标签 + 按视图切表；视图条右侧保留「批量解码」开关（`listTab`） |
| 动作 | `txn-view` / `txn-tab` / `txn-group-pick` | 切视图重置子标签；点会话行高亮并把详情切到该应用 / 域名的首个请求 |

> 布局（`v3.12`）：主工具栏按通道分化（网卡 easytshark / 应用与 Web FatbeansCreater）；应用 / Web 的列表区自上而下为 列表页签（封包列表 | 批量解码）→ 视图分类条（请求列表 / 会话 / 统计 / 拦截改写 + 子标签）→ 表格 → 底部列表筛选条；快捷筛选行在主工具栏下方（`renderFilterbar`）；功能坞顶部为图标页签行。
> 布局（`v3.13`）：与网卡工作台同构——左侧分类导航 `TXN_NAV` + 过滤表达式 + 分页条 + 底部请求详情 + 可收起功能坞；应用 / Web 工具栏带「获取进程」/「代理 127.0.0.1:8888」入口；系统进程对话框 `procs`（分组 / 搜索 / 多选 / 全选）见验收第 11 项。

不变量（`v3.8`）：

| 编号 | 不变量 |
|---|---|
| CH23 | 应用 / Web 页不出现网卡专属列（归属地、国家徽标、源 / 目的端口）；网卡页不出现 HTTP 事务列（v3.7 CH21）。三通道列集互斥 |
| CH24 | 请求 / 会话 / 统计 / 改写队列全部由 `js/data/txn-analysis.js` 纯函数派生；统计占比按请求数，且合计恒等于全量 |
| CH25 | 未解密（`CONNECT`）事务不得伪造方法与路径：方法显示「—」、路径显示「（隧道，未解密）」，只统计字节与域名 |

失败与降级（`v3.8`）：

| 事件码 | 触发 | 处置 |
|---|---|---|
| `TXN-3101` | URL 取不到主机（拼接异常 / 空 URL） | 主机列显示「—」，该请求仍进入统计的「未知」桶，不丢弃 |
| `TXN-3102` | 未解密隧道（无 MITM 明文） | 只呈现域名 / 字节 / 加密状态；方法、路径、状态码留空，提示在「证书与解密」面板开启解密 |

验收（`v3.8`）：

1. 应用抓包默认「请求列表」：列为时间 / 进程 / 方法 / 协议 / 主机 / 路径 / 状态 / 大小 / 归属，归属按 Exact·High·Inferred·Unknown 着色。
2. 应用「应用会话」：9 条请求聚成 4 个应用，行内显示运行态与归属质量；点行高亮并联动右侧详情。
3. 应用「拦截改写」：恰好 3 条（已修改 / 已拦截 / 已发送），空态提示指向「拦截器」面板。
4. Web 抓包默认「请求列表」：加密列区分 已解密 / 明文 / 隧道；子标签「隧道」筛出 `CONNECT` 事务。
5. Web「域名会话」：6 条请求聚成 4 个域名（`api.weixin.qq.com` / `stream.dingtalk.com` / `neverssl.com` / `example.org`）；处理结果列只显示非放行计数。
6. 两页「统计分析」各维度均有数据，请求数合计 = 全量；视图条右侧「批量解码」可切回，勾选与页脚计数不被视图切换清空。
7. `node tests/channels.check.js` 全绿（含第 10 节应用 / Web 分析断言）；`node --check` 26 个脚本通过；浏览器实测两页八视图切换无运行时错误。
8. （`v3.109`）应用页目标条为两行摘要 + 左侧应用列表（搜索 / 已选置顶 / 折叠）；应用 / Web 请求、会话、统计、拦截与批量解码表头同样支持拖拽调列宽与超宽横向滚动。
9. （`v3.110`）应用 / Web 页的请求、会话、统计、拦截、批量解码表与右侧功能坞、弹窗同样遵循「超宽即横向滑动」：表格按内容展开不截断，溢出容器支持拖动平移，目标条与状态栏在窄窗口下可横向滑动。
10. （`v3.111`）应用 / Web 工作台采用 FatbeansCreater 布局：主工具栏（配置 F4 / 目标进程 / 启动 / 挂机 / 停止 / 重开 / 清空 / 断点 + 快捷工具）；列表页签「封包列表 | 批量解码」；快捷筛选行（全部 / 发送 / 接收 / TCP / UDP / HTTP / HTTPS / WS·WSS / GET / POST / 正常放行 / 已拦截 / 已修改 / 已发送 / 重定向 / 已转发）；封包列表列为 序号 / 备注 / 时间 / 进程（Web 为来源）/ 协议 / 方法 / 访问地址 / 状态 / 数据长度 / 归属或加密；底部列表筛选条（生效条件 chip 点击移除 + 清空 + 已选中字节）；功能坞顶部为带图标的页签行。
11. （`v3.112`）应用 / Web 工作台对齐网卡：左侧分组导航（请求分类 / 应用会话或域名会话 / 统计分析 / 拦截改写队列，带计数）、过滤表达式（`method == POST` · `host contains X` · `status == blocked` · `pid == 7312` · `len >= 1000` · `&&` 组合）与快捷 chips、分页条、底部请求详情面板（可收起）；应用请求表 10 列（序号 / 时间 / 进程 / PID / 方法 / 协议 / 访问地址 / 状态 / 大小 / 备注，1600 视口不横向滚动），Web 请求表 10 列（序号 / 时间 / 来源 / 方法 / 协议 / 访问地址 / 状态 / 大小 / 加密 / 备注）；应用工具栏「获取进程」与应用列表「＋」打开系统进程对话框（19 个进程按桌面应用 / 后台进程 / 系统服务分组，搜索 + 分组 chips + 全选当前 / 全选全部 / 清空 + 多选 + 开始定向抓包）。
12. （`v3.118`）桌面应用请求表 10 列 序号 / 时间 / 进程 / PID / 方法 / 协议 / 访问地址 / 状态 / 大小 / 备注（无归属时 PID 显示「—」，列表不含归属列）；Web 请求表 10 列 序号 / 时间 / 来源 / 方法 / 协议 / 访问地址 / 状态 / 大小 / 加密 / 备注。


---

### 29.14 工作台外壳视觉基准与命令面板（`v3.14`）

> 结论：信息密度高的抓包工具不是「元素越少越好」，而是**每层只承担一种信息层级**——主体（包表 / 详情）高对比，导航与辅助控件退后；层级靠亮度微差与 1px 发丝描边表达，不靠阴影与重色分割线（Linear 2026 刷新、Vercel Geist 色阶、JetBrains Islands 的共同结论）。键盘优先入口（命令面板）让高频动作不必在工具栏与菜单之间找（Raycast / Linear）。

| 维度 | 基准（v3.14） | 说明 |
|---|---|---|
| 画布 | 中性炭底 `#0A0B0D` + 极弱单色顶光 | 去掉蓝紫径向渐变；外壳栏 / 舞台 / 规范面板用中性灰阶（`#0F1114` / `rgba(16,18,22,.92)`） |
| 导航退后 | 图标轨背景 = 主区底色（`--tk-bg`） | 仅选中项用 `--tk-selected` 浅底 + 左侧 3px 主色条；标签 10px；采集点描边同步底色 |
| 描边与圆角 | 1px 发丝描边，平台令牌圆角（Windows 4–8 / macOS 6–12 / Android 12–16） | 表头 / 卡片 / 弹窗沿用平台令牌，不新增重色分割线 |
| 强调色 | 单一主色（各平台 accent）+ 独立状态色 | 主按钮只给当前通道的采集动作；状态色（正常 / 拦截 / 修改 / 发送 / 迟到）不混用 |
| 焦点与可访问 | 窗口内 `:focus-visible` 2px 主色描边；纯图标按钮 `aria-label` + `title`；当前页 `aria-current="page"` | 行 / 命令项用内描边避免覆盖选中条 |
| 动效 | 弹窗 / 菜单 / 命令面板 0.12–0.16s 进入；`prefers-reduced-motion` 全部降级 | 反馈即时，不做持续装饰动画 |
| 空态 | 图标（20px，40% 不透明度）+ 11.5px 说明文字 | `emptyCell(colspan, text)` 统一生成 |
| 命令面板 | Ctrl/⌘+K 或顶栏搜索图标；`page:` / `panel:` / `dialog:` / `act:` 四类命令 | 38 项分「跳转页面 / 打开面板 / 常用动作」；↑↓ 选择、Enter 执行、Esc 关闭 |

| 概念 | 实现（原型） | 说明 |
|---|---|---|
| 命令集合 | `cmdkCommands()` / `cmdkFiltered()` / `renderCmdk()`（`js/components/workspace-chrome.js`） | 页面 5 + 当前通道面板（按 `panelVisible`）+ 常用动作 19（v3.15）；关键字含中英文与快捷键（`f4` / `f5` / `f6` / `f7`）；搜索按标题前缀 > 包含 > 关键字排序 |
| 执行 | `runCmdk(id)`（`js/core/actions.js`） | `page:` → `setPage`；`panel:` → 展开功能坞并切面板；`dialog:` → 打开对话框（`procs` 同时刷新获取时间）；`act:` → 采集 / 主题 / 功能坞 |
| 键盘 | `events.js` 文档级 keydown | Ctrl/⌘+K 开关；面板打开时拦截 ↑/↓/Enter/Esc；输入法组合中不执行 Enter |
| 状态 | `state.cmdOpen` / `cmdQuery` / `cmdIndex` / `cmdRecent` | 关闭时清空查询与下标；重渲染通过 `data-focus="cmdk-q"` 恢复焦点与选区；`cmdRecent` 记最近 5 条，空查询时置顶为「最近使用」分组；`v3.16` 起经 `loadCmdRecent()` / `saveCmdRecent()` 写入 `localStorage`（键 `netlens.cmdRecent.v1`）跨刷新保留，存储不可用时静默降级为会话内 |
| 主题偏好 | `state.themePref`（light / dark / system）+ `resolveTheme()` / `cycleTheme()`（`js/core/ui-kit.js`） | system 跟随 `prefers-color-scheme` 并监听 `change` 重渲染；外壳按钮三态循环并提示下一态；`?theme=system` 直达 |
| 强调色预设 | `ACCENT_PRESETS`（`js/data/tokens.js`）+ `tokensOf()` + `syncAccentPick()` | 7 档（平台默认 + 海洋蓝 / 靛蓝 / 青碧 / 琥珀 / 玫红 / 紫罗兰），亮暗各一套 5 个 accent 令牌；`?accent=teal` 直达；≤1100px 隐藏色点 |
| 对比度自检 | `contrastRatio()` / `contrastRows()`（`js/pages/spec.js`） | 对当前令牌（含预设与半透明叠加）实时计算 6 组比值：AA ≥ 4.5 / 大字 ≥ 3 / 不足 < 3 |
| 令牌对比度 | `design/tokens/platform-tokens.json` v3.0 + `tests/contrast.check.js` | 六端 × 亮暗 6 组前景 / 背景与 7 档预设（亮暗各 3 组）全部 ≥ 4.5 : 1（最低 4.52）；亮色压深 `muted` / `accent`，暗色保留高亮主色改用深色 `accentFg`；自检同时逐键校验 `js/data/tokens.js` 副本与唯一来源一致 |

验收（`v3.14`）：

1. 外壳分段控件（平台 / 页面）为深色底、文字不截断（修复 `.win .seg` 覆盖）；画布无蓝紫渐变。
2. 图标轨与主区同底，选中项浅底 + 左侧主色条，当前页带 `aria-current="page"`；纯图标按钮均带 `aria-label` 与 `title`。
3. Ctrl/⌘+K 或顶栏搜索图标打开命令面板（默认 38 项 / 3 组）；输入「进程」剩 2 项，↓ 后 Enter 打开系统进程对话框（19 行）；输入「web」Enter 跳到 Web 页且通道切到 web；「主题」Enter 切换亮 / 暗。
4. 表格筛选无命中时显示图标 + 说明空态；`prefers-reduced-motion` 下弹窗 / 菜单 / 命令面板无动画。
5. `node tests/channels.check.js` / `toolbox.check.js` / `wechat.check.js` 全绿，`node --check` 全量通过，`node tools/doc-lint.js` 通过；无头 Chrome 实测控制台 0 报错。
6. （`v3.15`）主题按钮按 亮色 → 暗色 → 跟随系统 循环，按钮文字与 `title` 提示下一态；偏好为跟随系统且系统为暗色时 `state.theme === "dark"`、`html[data-theme="dark"]`；`?theme=system` 直达。
7. （`v3.15`）外壳 7 个强调色点：点选青碧后 `--tk-accent` 为 `#0D9488`、`--tk-selected` 为 `#D2EEE9`，规范面板主色色块、对比度自检与「强调色」一行同步；`?accent=violet` 直达；平台默认项恢复各端主色。
8. （`v3.15`）规范面板「对比度自检（WCAG AA）」显示 6 组比值与 AA / 大字 / 不足徽标，切换平台 / 主题 / 强调色后实时重算；命令面板 47 项，搜索「导出」首项为「导出当前会话」，执行后再次打开顶部出现「最近使用」分组且最多 5 条；「切换批量解码」在应用 / Web 页切到批量解码表，在网卡页提示属于应用 / Web 通道。
9. （`v3.16`）令牌源 v3.0：六端 × 亮暗规范面板对比度自检全部为 AA（最低 4.52 : 1；iOS 亮色次要文字由 2.92 升到 4.75，Linux / macOS / iOS / HarmonyOS 主按钮文字 ≥ 4.69，青碧预设亮色主按钮文字由 3.74 升到 5.47）；切换 6 端 × 亮暗不再出现「大字 / 不足」徽标；`node tests/contrast.check.js` 通过（含副本与唯一来源逐键一致、7 档预设亮暗全部达标）。
10. （`v3.16`）命令面板执行命令后刷新页面，再次打开命令面板顶部「最近使用」分组仍保留（最多 5 条、最近执行的排最前、重复执行只置顶不重复）；`localStorage` 不可用时静默降级为会话内，命令面板与自检均不报错。

### 29.15 桌面客户端复刻原型 v3.16（`v3.116`）

> 结论：原型（`docs/ui-prototype/netlens-ui-platforms.html` v3.17）是视觉与交互的唯一基准；桌面客户端（`src/NetLens.UI`，手写 Avalonia 控件树 + MVVM）按同一套外壳尺寸、令牌与交互复刻，不维护第二套视觉。原型改版时先改原型与自检，再按本节映射落到控件树。

| 概念 | 桌面实现（`src/NetLens.UI`） | 说明 |
|---|---|---|
| 外壳尺寸 | `ShellMetrics`（`ShellChrome.cs`） | 图标轨 64 / 顶栏 42 / 工具栏 38 / 状态栏 28 / 选择列表 228、折叠 34 / 功能坞 256 / 圆角 8·4·6；窗口 1300×730（最小 1120×640） |
| 图标轨 | `MainWindow.BuildRail` / `AddRailItem` | `SurfaceAlt` 底 + 右 1px 分隔；brand 26px 主色圆角 6；条目 54×50、图标 18、标签 10px；选中 `Selected` 底 + 左侧 3×22 主色条 + 半粗；三通道条目右上 6px 采集点（采集中 `OkFg`）；底部「会话」带数量徽标（`Library.SessionItems.Count`）与「配置」 |
| 合并顶栏 | `MainWindow.BuildTopBar` | 42px：会话按钮（7px 状态点 + 会话名 + 状态胶囊，点击进会话管理）+ 竖分隔 + 目标摘要两行（11.5 半粗 / 10 次要）+ 右侧图标入口（通道专属 sliders / apps / gear、搜索 Ctrl+K、列表显隐、配置）+ 主题三态（sun / moon / monitor，System→Light→Dark 循环，应用后重建窗口并保留位置）+ 7 档强调色点（18×18，外环 2px 选中，内 10×10 色块） |
| 单行工具栏 | `MainWindow.BuildToolbars` / `BuildToolbar` + `ShellToolButton` | 38px，按通道三套：网卡「开始抓包 / 停止抓包 / 分析文件 / 保存 / 捕获过滤… / 断点」；应用「获取进程 / 启动 / 停止 / 挂机 / 重开 / 清空 / 断点」；Web「代理 {端口} / 启动 / 停止 / 挂机 / 重开 / 清空 / 断点」。右侧 7 组面板二级菜单（检查 / 分析 / 改写 / 发送 / 服务 / 工具 / 系统，`WorkspacePanelCatalog.Descriptors` 按 `Group` 分组，Popup 贴按钮下缘，点选即打开功能坞对应面板） |
| 状态栏 | `MainWindow.BuildStatusBar` | 28px：左 = 采集点 + 抓包中 / 已停止 + 通道 + 计数（网卡：数据包总数 · 总字节数 / 显示 / 网卡名；其他页：当前配置 · 已捕获 / 已显示 / 已拦截 / 已修改 / 已发送）+ 通知位；右 = 代理 / API / WebHook / MCP 四个服务开关（6px 点 + 10px 标签，开启 `OkFg` 点 + `AccentText` 字，点击确认后切换：代理改 `ProxyEnabled`，其余为界面态） |
| 左侧选择列表 | `MainWindow.UpdatePicker` / `BuildNicPicker` / `BuildAppPicker` | 228px 卡片：网卡「网卡列表 N 张」+ 刷新 + 隐藏，行（选中 `AccentSoft` + 主色边、`☑/☐`、pulse / stop 图标、名称 + 副标题地址 / 无地址、`主选` / `离线` 标签）；应用「应用列表 运行中 N 个」+ 刷新 + 获取进程，搜索框（应用名 / PID / 路径），行（已选置顶、名称 + PID、路径）。折叠为 34px 细轨（展开按钮 + 数量），仅网卡 / 应用页显示 |
| 网卡工作台 | `CapturePage` + `GroupNav` + `FilterBar` + `PagerBar` + `DetailDock` | 左侧 136px 分组导航（数据包：全部数据包 / ARP / ICMP / ICMPv6；通信会话：TCP / UDP / DNS / HTTP / SSL·TLS / SSH 会话；进程分析；统计分析：IP / 协议 / 国家统计）+ 主卡片（38px 查询行：搜索图标 + 过滤表达式输入 + 清空 + 查找 + 快捷 chips TCP / UDP / DNS / TLS / HTTP / ARP + 共 N 条 + 工具；表格 12 列 序号 / 时间 / 源 IP / 源归属地 / 源端口 / 目的 IP / 目的归属地 / 目的端口 / 协议 / 长度 / 信息 / 操作（源 IP 带国家码徽标，「会话」按钮跳转到对应会话并高亮联动）；分页脚「共 N 条 · 第 x / y 页」+ `‹ 1 … p-1 p p+1 … y ›` +「字节面板」；底部 236px 检查面板内嵌 `DetailDock`，选中包自动展开；归属地列数据来自 `GeoIpDatabase`（离线 IPv4 国家库，公网 IP 显示国家码 + 中文国名，国家统计按真实国家聚合））+ 右侧可收起功能坞 |
| 应用 / Web 工作台 | `TxnWorkbenchPage` | 同三栏：查询行快捷 chips（应用：GET / POST / HTTPS / WS / 已拦截 / 已修改；Web：HTTP/1.1 / HTTP/2 / WS / 隧道 / 已拦截）+「批量解码」+「工具」；请求表 10 列（应用：序号 / 时间 / 进程 / PID / 方法 / 协议 / 访问地址 / 状态 / 大小 / 备注；Web：序号 / 时间 / 来源 / 方法 / 协议 / 访问地址 / 状态 / 大小 / 加密 / 备注；备注列显示 拦截 / 改写 / 发送，归属质量仅在详情面板与「按应用」视图显示）；底部「列表筛选」条（过滤表达式生效时出现，当前表达式胶囊 + 清空 + 已选中 N 字节）；分页脚「详情面板」按钮；批量解码表（包 / 协议 / Hex 预览，取前 2 包各 48 B） |
| 功能坞 | `MainWindow.RebuildDock` / `ToggleDock` / `SetDock` | 256px：顶部 22 面板图标页签（26×26，横向滚动 + 滚轮横滚）、头部（图标 + 标题 + 分组胶囊 + 关闭）、正文（说明 + 分组 / 标识 / 模块 / 能力 KV +「在面板工作台中打开 →」经 `PanelWorkbenchPage.RequestOpen`）、页脚（索引 / 总数 · 通道 · 采集状态）；顶栏列表显隐图标或命令面板 `panel:` 均可开关 |
| 命令面板 | `CommandPalette` + `MainWindow.BuildPaletteCommands` | Ctrl+K；52 项 = 跳转页面 10 + 面板 22 + 常用动作 19（与原型同 id）；分组标题 + 行高 32；空查询「最近使用」置顶（最多 5 条，`%LOCALAPPDATA%/NetLens/ui-cmd-recent.json` 跨重启保留）；输入按 标题前缀 > 包含 > 关键字 > 说明 排序；↑↓ / Enter / Esc 由面板优先处理，Esc 先于全局快捷键 |
| 主题与强调色 | `UiTheme`（`UiPalette` / `AccentPresets` / `SetAccent`） | 亮暗令牌与原型 `tokens.js` 一致（light `#F3F3F3` / `#FFFFFF` / `#1B1B1B` / `#5D5D5D` / `#0067C0`，dark `#202020` / `#2B2B2B` / `#FFFFFF` / `#C7C7C7` / `#4CC2FF`），新增 `Overlay`；7 档预设（平台默认 + 海洋蓝 / 靛蓝 / 青碧 / 琥珀 / 玫红 / 紫罗兰）各 5 个 accent 令牌；强调色写 `%LOCALAPPDATA%/NetLens/ui-accent.txt` |
| 非通道页 | `MainWindow.ApplyPage` / `ApplyNav` | 会话管理 / 配置中心 / 归属诊断 / 微信 / 面板工作台 / 工具箱 / 插件中心：顶栏、工具栏、选择列表隐藏，页面占满主区，图标轨选中项高亮，状态栏保留（通道沿用 `LastCaptureChannel`） |

验收（`v3.116`）：

1. `dotnet build src/NetLens.UI/NetLens.UI.csproj -c Release` 0 警告 0 错误（Release 开 `TreatWarningsAsErrors`）。
2. 网卡页外壳尺寸与原型一致（64 / 42 / 38 / 28 / 228 / 256）；三通道条目采集点、会话徽标、选中主色条正常；图标轨 / 顶栏 / 工具栏 / 状态栏在 1300×730 下不溢出。
3. 应用页「获取进程」弹出系统进程对话框；应用列表可搜索、已选置顶；查询行「批量解码」切到批量解码表（包 / 协议 / Hex 预览），「工具」开关功能坞；过滤表达式生效时出现列表筛选条。
4. Ctrl+K 打开命令面板（52 项 / 3 组），输入「主题」过滤到 1 项，Enter 执行；重启后最近使用仍置顶。
5. 顶栏列表显隐图标折叠选择列表为 34px 细轨（图标 + 数量）并可展开；功能坞 22 页签可横向滚动，「在面板工作台中打开」跳到面板工作台并定位该面板。
6. 主题三态循环（亮 → 暗 → 跟随系统）重建窗口后位置保留；7 档强调色点切换即重建并落盘 `ui-accent.txt`。
7. 非通道页（会话 / 配置 / 面板工作台等）顶栏与工具栏隐藏、图标轨选中、状态栏正常；Web 页不显示选择列表。
8. `NetLens.UI.Tests` 212 / `NetLens.Architecture.Tests` 31 全绿（含 `ShellPages_AllRoutedToPageRoots`）；`node tools/doc-lint.js` 通过。

## 30. UI 实现架构：MVVM 与界面服务（`v3.10` 新增）

> 本节回答两个落地问题：**界面怎么写**（View / ViewModel / 命令 / 数据流）与**界面能调什么**（UI 服务清单及其边界）。
> 内核 / 模块 / 服务 / 应用层的职责与依赖方向见主文档 §2–§9；本节只约定 UI 这一层内部的形状。

### 30.1 分层与依赖方向

| 层 | 组成 | 允许依赖 | 禁止 |
|---|---|---|---|
| 视图 View（C# 构建控件树，无 `.axaml`） | 控件树、样式、模板、动画 | 本页 ViewModel 的公开属性与命令、`Ui`/`UiTheme` 帮助类与设计令牌 | 业务逻辑、调用用例/服务、`new` 服务对象、读写文件或网络、直接 `Dispatcher.` 静态调用 |
| 视图模型 ViewModel | 状态、命令、校验、DTO 投影、面板可见性 | 应用层用例与 DTO、UI 服务契约（§30.3）、Kernel 模型（只读） | 引用 `Avalonia.Controls.*` / `TKCode.Arc.*` 类型、持有 `Window`/`Control`、直接访问 SQLite/HTTP |
| UI 服务（`NetLens.UI.Services`） | 导航、弹窗、通知、主题、面板、剪贴板、文件选择、忙碌、快捷键、本地化、浮层、错误呈现、调度 | App 契约与用例、Kernel 模型 | 业务规则、直接改 ViewModel 状态、反向调用 View |
| 组合根（`AppComposition`） | DI 注册、ViewModel 解析、窗口与页面装配 | 以上全部 | 出现在 View 或 ViewModel 内部（Service Locator 禁止） |

**必须**：依赖只允许单向 `View → ViewModel → (用例 | UI 服务)`；UI 服务实现可以依赖 App/平台契约，但**不得回调 ViewModel**，状态变化只经 `IAppEventBus` 或命令返回值。
**必须**：VM 与 UI 服务之间只经接口通信；接口集中在 `src/NetLens.UI/Services/UiServiceContracts.cs`（该文件不引用 Avalonia，可被移动端/命令行复用），Avalonia 类型只允许出现在同目录 `UiServices.cs`。
**禁止**：ViewModel 里出现 `Avalonia.*`（含 `Dispatcher`、`IBrush`、`Thickness`）；跨线程一律经 `IUiDispatcher`。

### 30.2 ViewModel 规范

| 项 | 约定 |
|---|---|
| 基类 | 手写 `ObservableObject`（`SetProperty`/`OnPropertyChanged`）+ `AsyncCommand`（ADR-0001）；**不引** `CommunityToolkit.Mvvm`，不依赖源生成 |
| 属性 | 私有字段 + `SetProperty(ref field, value)`（值相同不通知）；派生属性在 setter 内显式 `OnPropertyChanged(nameof(...))` |
| 命令 | `AsyncCommand`：执行期自禁用（防重复触发），`CanExecute` 由状态派生并 `RaiseCanExecuteChanged()` 联动；**禁止** `async void`、禁止命令里 `catch` 后静默 |
| 线程 | 只经 `IUiDispatcher.Post/InvokeAsync` 回 UI 线程；热路径列表用 `BatchObservableCollection<T>`（见下行「集合」）；视图侧仍有工作台 500 ms 轮询 + `_posted` 去抖（见主文档 §7.1） |
| 集合 | 热路径列表（每轮批量追加）用 `BatchObservableCollection<T>`（F299）：33 ms 窗口（约 30 Hz）合并通知，尾部 `Add`/`AddRange` 合并为一条多元素 `Add`，其余变更合并为一条 `Reset`，批次末尾调用 `Flush()` 冲刷尾批；低频或小列表仍可用 `ObservableCollection<T>`；已接入 `CaptureViewModel.Packets`、`MainViewModel.PacketRows`、`CapturePage` / `TxnWorkbenchPage` 四表、`LogPanel` |
| 生命周期 | 实现 `IActivatable`（`Activate`/`Deactivate`）与 `IAsyncDisposable`；`Deactivate` 内退订 `IAppEventBus`、取消在飞任务、停定时器 |
| 数据 | 只持有 DTO/值类型；不持有可变共享对象（会话、包数组）的引用，按需经用例取投影 |
| 可测 | 每个 ViewModel 至少 1 个 headless 用例（`Avalonia.Headless`）：命令可执行性 + 状态迁移；UI 服务用假实现注入 |
| 命名 | `XxxViewModel` ↔ `XxxView`；一个 View 一个根 VM；页面级 VM 由页签/会话创建，壳级 VM 单例 |

**必须**：ViewModel 构造完成即有效（依赖全部注入，禁止 `Initialize()` 二段式）。
**禁止**：ViewModel 之间直接互相引用；协作经共享用例、`INavigationService` 参数或事件总线。

### 30.3 UI 服务清单与契约

> 数量上限 **13 个**；新增须同步本节与 §30.8 验收，并说明「为何不能并入已有服务」。
> 口径（v3.14 澄清）：本节 13 个是**框架级 UI 服务契约**（不触碰业务）；§26.5 的 8 个是**领域界面服务**（工作台 / 统计 / 比对等编排），两组不重名、不重复计数。

| # | 契约 | 职责 | 关键成员（落地签名） | 失败码 |
|---|---|---|---|---|
| 1 | `IUiDispatcher` | UI 线程调度、投递、模态等待 | `bool CheckAccess()`, `void Post(Action)`, `Task InvokeAsync(Func<Task>)` | `UI-3001` |
| 2 | `INavigationService` | 页面导航（路由即 `ShellPage`）、返回栈 | `bool Navigate(ShellPage)`, `bool GoBack()`, `ShellPage Current`, `event Navigated` | `UI-2001` |
| 3 | `IDialogService` | 确认/提示模态框 | `Task<bool> ConfirmAsync(title, message, confirm, cancel)`, `Task AlertAsync(title, message, close)` | `UI-3001` |
| 4 | `INotificationService` | 通知中心，按码+文案去重、保留 100 条 | `void Show(UiNotificationLevel, string code, string message)`, `void Dismiss(string code)`, `History`, `event Notified` | `UI-2001` |
| 5 | `IShellBusyService` | 全局忙碌与进度（可嵌套计数） | `IDisposable Begin(string title)`, `void Report(int percent)`, `bool IsBusy`, `event Changed` | — |
| 6 | `IThemeService` | 外观（系统/亮/暗）、动效等级 | `UiAppearance Appearance`, `UiMotionLevel Motion`, `Task ApplyAsync(UiAppearance, UiMotionLevel)` | `CFG-2001` |
| 7 | `IPanelService` | 面板注册/显隐（§26.3） | `void Register(UiPanelDescriptor)`, `bool SetVisible(string id, bool visible)`, `Panels`, `double DockWidth { get; set; }`, `WorkspaceLayoutService Layout`, `event Changed` | `WKS-2001` |
| 8 | `IClipboardService` | 文本复制（失败返回 `false` 由调用方提示） | `Task<bool> SetTextAsync(string)` | `UI-3002` |
| 9 | `IFilePickerService` | 打开/保存，返回本地路径 | `Task<IReadOnlyList<string>> PickOpenAsync(UiFilePickerOptions)`, `Task<string?> PickSaveAsync(UiFilePickerOptions)` | `UI-3002` |
| 10 | `IShortcutService` | 快捷键注册、冲突检测 | `void Register(UiShortcutBinding)`, `IReadOnlyList<UiShortcutConflict> Validate()` | `UI-2001` |
| 11 | `ILocalizationService` | zh-Hans/en 文案，缺键回退键名 | `string this[string key]`, `Task SwitchAsync(string culture)`, `string Culture` | `CFG-2001` |
| 12 | `IOverlayService` | 浮层/菜单宿主（挂到 `OverlayLayer`） | `bool Show(object content)`, `void CloseAll()`, `bool IsOpen` | `UI-2001` |
| 13 | `IUiErrorPresenter` | 统一错误呈现：码 + 文案 | `void Present(ErrorInfo)`, `void PresentFatal(Exception)`（`UI-3001`） | `UI-3001` |

**必须**：13 个契约与实现分别在 `src/NetLens.UI/Services/UiServiceContracts.cs` 与 `UiServices.cs`；组合根把 13 个单例再聚合成 `UiServices` 快照（唯一注入点，替代容器定位）。
**必须**：服务实现不缓存业务数据；`IPanelService` 的显隐 / 坞宽读写 Kernel `WorkspaceLayoutService`（布局状态落 `config/workspace.json`，见 §26.3 / §26.7），`UiLayout` 的 `ui-layout.json` 仅保留页签面板开关兼容。
**必须**：`IThemeService` 只经主题 API 改外观（§31.3），禁止局部硬编码颜色。
**禁止**：新增「窗口服务/屏幕服务/控件工厂」这类把 Avalonia `Window`/`Control` 类型暴露给 VM 的契约；`v3.117` 的 `IShellWindowService` 只含 `OpenFollow` / `OpenModify` 两个动作方法（返回 `void`，签名不出现窗口类型），属于外壳动作契约，不计入本节 13 个框架级服务。

### 30.4 装配与生命周期

| 项 | 约定 |
|---|---|
| 注册 | `AppComposition.RegisterUiServices`：13 个契约全部单例注册，再聚合成 `UiServices` 快照（与单契约同实例） |
| 解析 | 无反射、无容器定位：`App.OnFrameworkInitializationCompleted` 显式 `new MainWindow(graph.Get<ShellChromeViewModel>(), graph.Get<UiServices>())`（`v3.117` 起窗口只接收外壳视图模型与 `UiServices` 快照） |
| 会话绑定 | 页面根控件随 `ShellPage` 切换显隐（一页一通道）；窗口关闭时 `ComponentGraph.Dispose()` 统一释放 |
| 首屏 | 壳级 VM 只允许初始化 T0/T1 资源（主文档 §16.7）；页面数据在 `Loaded` 后分片加载 |
| 插件 | 插件面板只拿到 `INotificationService` / `IDialogService` / `IUiErrorPresenter` 三个契约，拿不到全局容器 |
| 冒烟 | `UiServiceTests.Composition_RegistersAllUiServices` 断言 13 个服务可解析且与快照同实例 |

**禁止**：View 构造函数里启动长任务或订阅事件；**禁止**：`App.Current.Services` 之类的全局定位。

### 30.5 视图与控件规则

**必须**：视图用 C# 构建控件树（ADR-0001）：一个页面一个 `XxxPage` 类，经 `Root` 暴露根控件，与 `XxxViewModel` 一一对应。
**必须**：页面只做「绑定属性 + 转发选择事件 + 用 `Ui.*` 帮助类拼装控件」；出现业务判断即视为违规。
**必须**：控件一律经 `Ui`（`Ui.Text`/`Ui.Clickable`/`Ui.Input`/`Ui.TableList`/`Ui.Card`/`Ui.Empty` 等）与 `UiTheme` 令牌产出，页面不直连第三方控件库命名空间（§31.5）。
**必须**：颜色/字号/间距/圆角只走设计令牌（`UiTheme.Palette`，§23.6），不在页面写十六进制色值。
**应该**：动效跟随 `IThemeService.Motion`（Full / Reduced / Off），系统"减少动态效果"时自动降为 Reduced。
**必须**：`Ui.TableList` 的行模板必须容忍 `null` 内容——列表 `Clear()` / `Reset` 时 Avalonia 会用 `null` 重建行容器（容器回收路径），行取值器若不判空会抛 `NullReferenceException`（v3.45 修复：`Ui.BuildRow` 对 `null` 直接给空行，所有列表共用一处守卫）。

### 30.6 可测试性与架构守护（ArchTest）

| 断言 | 状态 | 说明 |
|---|---|---|
| `UiViewModels_ExposeNoAvaloniaOrArcTypes`：ViewModel 的属性/字段/构造参数不出现 `Avalonia*` / `TKCode.Arc*` 类型 | ✅ 已实现（`NetLens.Architecture.Tests`） | 保住 VM 可测性 |
| `UiServiceContracts_ExposeNoUiFrameworkTypes`：`NetLens.UI.Services` 公开类型（契约 + 聚合快照）不出现 Avalonia/Arc 类型 | ✅ 已实现（v3.17） | 契约可被移动端/命令行复用 |
| `ShellPages_AllRoutedToPageRoots`：每个 `ShellPage` 成员都在 `MainWindow` 登记页面根控件 | ✅ 已实现（v3.17，源码扫描） | 缺失即导航后空白页 |
| `UiServiceImplementations_DoNotReferenceModules`：`src/NetLens.UI/Services/*.cs` 不出现 `NetLens.Modules` | ✅ 已实现（v3.17，源码扫描） | 只能经 App 用例，防止 UI 直连模块 |
| VM 只经构造注入拿依赖（扫描构造参数类型） | ⏳ 待补（`ShellViewModel` 等外壳 VM 注入子 VM，规则需先收窄） | 反射扫描构造函数参数类型 |

**必须**：已实现项进 `NetLens.Architecture.Tests`；待补项按里程碑补齐，补齐前由代码评审守护。
**必须**：服务与视图模型用例放 `NetLens.UI.Tests`；服务用假实现注入（`InlineDispatcher`），不启动 Avalonia 消息循环。
**应该**：每个工作台页至少 1 条"加载 → 筛选 → 选中 → 详情"的 headless 链路用例（对齐《编程与架构规范》§12.2 L4）。

### 30.7 失败、降级与事件码

| 场景 | 处理 | 码 |
|---|---|---|
| 导航目标缺失 / 弹窗构建失败 / 快捷键冲突 | 保留当前页，Toast 提示，不阻断其余交互；冲突项在快捷键页标红 | `UI-2001` |
| UI 服务未注册 / VM 解析失败 / 未处理异常 | 该区域降级为占位卡片（含错误码与重试入口），其余界面可用；Critical 先落盘再提示 | `UI-3001` |
| 剪贴板/文件选择被拒或失败 | 可重试提示，复制大对象前确认；不静默失败 | `UI-3002` |
| 主题/语言应用失败 | 回退默认外观与 zh-Hans，记录 `CFG-2001`，不重启 | `CFG-2001` |
| 面板布局恢复失败 | 回退默认布局并提示"已重置布局" | `WKS-2001` |

**必须**：面向用户只显示本地化文案 + 可复制的码；异常对象只进日志与"复制详情"。

### 30.8 验收清单（`v3.10`）

1. ArchTest 已实现项全绿（§30.6）；`NetLens.UI` 内 VM 对 Avalonia/Arc 类型引用 0 处。
2. 13 个 UI 服务均可在组合根解析，且与 `UiServices` 快照同实例（服务缺失即启动断言失败）。
3. 导航 / 通知去重 / 快捷键冲突 / 本地化切换 / 忙碌嵌套 5 条服务用例通过（`tests/NetLens.UI.Tests/UiServiceTests.cs`）。
4. 真实调用点已接线（v3.18 起 13 个契约中 12 个已接线）：`IUiDispatcher`（工作台三处 `_posted` 去抖）、`IClipboardService`（主窗口 / 追踪流复制）、`INavigationService`（左侧导航）、`IFilePickerService`（会话管理导入 / 导出「浏览」）、`IShortcutService`（4 个手势 + 冲突告警）、`IDialogService`（抓包中清空确认）、`INotificationService` + `IUiErrorPresenter`（状态栏右侧通知位）、`IShellBusyService`（导入 / 导出）、`IThemeService`（配置中心外观）、`ILocalizationService`（壳级标题与确认文案）、`IPanelService`（工作台面板注册 / 显隐 + 配置中心开关，§26.3 落地现状）；`IOverlayService` 待 §24 上下文菜单宿主落地后接入。
5. 首屏不触发 T2–T4 资源加载（主文档 §16.7、§16.10 验收）。
6. 任一 UI 服务缺失时，界面降级为占位且可继续操作（手工注入空实现验证）。

### 30.9 外壳 MVVM 落地现状（`v3.117`）

> `v3.117` 起桌面外壳与三张工作台按 §30.1 完成前后分离：视图只保留控件树与绑定，状态 / 命令 / 投影全部在视图模型，窗口级动作在 `ShellCommandService`。

| 视图（`src/NetLens.UI`） | 视图模型（`ViewModels/`） | 职责划分 |
|---|---|---|
| `MainWindow.cs`（外壳纯视图） | `ShellChromeViewModel` | 图标轨 / 合并顶栏 / 单行工具栏与七组面板 Popup 菜单 / 状态栏 / 选择列表布局 / 功能坞 / 命令面板命令目录；`BindChrome()` 只做属性 → 控件写入，点击一律执行 VM 命令 |
| 选择列表（`MainWindow.BuildPicker`） | `ChannelPickerViewModel` | 网卡 / 应用两套行投影、折叠细轨、搜索过滤（`AppFilter`）、可见性与计数 |
| `CommandPalette.cs` | `CommandPaletteViewModel` | 52 项命令目录、相关度排序、最近使用 5 条（`ICommandRecentStore`）、键盘上下移动与执行 |
| `CapturePage.cs` | `CaptureWorkbenchViewModel` | 分组导航（`View` / `Tab`）、分页、包 / 流 / 统计 / 进程四表投影、排序、检查面板开关、选中与详情 / 备注委托 |
| `TxnWorkbenchPage.cs` | `TxnWorkbenchViewModel` | 应用 / Web 双通道复用（`Mode`）；请求 / 分组 / 统计 / 阻断 / 批量五表投影、列表筛选、批量解码、右键菜单项（`RequestMenu`）、选中与详情 / 备注委托 |
| `WorkbenchChrome.cs` | `GroupNav` / `PagerBar` 只读视图模型数据 | `GroupNav` 不再自持选中态，点击只回调 `onSelect`；`PagerBar(PagerViewModel)` 按 `Summary` / `Buttons` 重绘 |
| `FilterBar.cs` | `FilterBarViewModel` | 过滤表达式双向同步、快捷 chips 开关、`ApplyCommand` / `ClearCommand`、计数文案 |

| 新增组件 | 位置 | 说明 |
|---|---|---|
| `BindingScope` | `ViewModels/BindingScope.cs` | 视图侧绑定助手：`Watch(source, property, apply)` 立即应用并订阅、`WatchAll`、`Add(Action)` 统一退订（`IDisposable`） |
| `ShellCommandService` | `Services/ShellCommandService.cs` | 窗口级动作服务：`RunSafeAsync`、`CopyAsync`、`SaveBytesAsync`、`ExportPacketPayloadAsync`、`ExportCurrentAsync`、`ClearPacketsAsync`、`PickAppsAsync`、`PickStartupAppsAsync`、`RefreshCurrentAsync`、`CycleThemeAsync`、`SetAccent`、`PickDiagnosticsPathAsync`、`OpenFollow`、`OpenModify`、`OpenPanelInWorkbench`、`OpenAttributionDiagnostics` |
| `IAppPickerDialogService` | `Services/UiServiceContracts.cs`（实现 `AppPickerDialogService`） | 打开系统进程选择对话框，返回 `AppCaptureSelection?` |
| `IShellWindowService` | `Services/UiServiceContracts.cs`（实现 `ShellWindowService`） | 打开追踪流窗口与改包 / 封包对话框（不向 VM 暴露窗口类型） |
| `ICommandRecentStore` | `Services/UiServiceContracts.cs`（实现 `JsonCommandRecentStore`） | 命令面板最近使用记录，落盘 `%LOCALAPPDATA%/NetLens/ui-cmd-recent.json` |
| `WorkbenchViewModels` | `ViewModels/WorkbenchViewModels.cs` | 组合根按通道各建一个 `TxnWorkbenchViewModel` 单例（`App` / `Web`）供外壳装配 |
| `NavModels` | `ViewModels/NavModels.cs` | 分组导航与分页的只读投影：`NavItem` / `NavGroup` / `PillState` / `KvRow` / `PageButtonItem` |

**必须**：视图不持有业务状态与业务判断；`MainWindow` 只保留控件字段、事件订阅（经 `_scope` 统一退订）与旧面板页所需的兼容转发成员。
**必须**：其余 20 个面板页（`DetailDock`、`LibraryPage`、`PanelWorkbenchPage`、`WeChatPage`、`ToolboxPage`、`ConfigPage`、`PluginCenterPage`、`DiagPage` 及各面板）暂保持 `(…, MainWindow host)` 构造，经 `host` 的 `RunSafeAsync` / `CopyAsync` / `SaveBytesAsync` / `ExportPacketPayloadAsync` / `OpenFollow` / `OpenModify` / `AddShortcut` / `ToggleDock` 兼容转发工作；后续按本节同一模式逐页迁移，迁移完成后再收紧 `MainWindow` 的转发成员。
**应该**：新增视图统一 `构造(ViewModel vm, MainWindow host)`，绑定经 `BindingScope`，窗口重建时由 `MainWindow.Dispose()` 释放页面与绑定作用域（视图模型是组合根单例，不随窗口销毁）。

验收（`v3.117`）：

1. `ShellChromeViewModel` 不引用 `Avalonia.*`；`MainWindow` 不再包含业务判断（仅属性写入、命令执行与控件树拼装）。
2. `MainWindow` 的 `_pageRoots` 仍登记全部 10 个 `ShellPage`（`ShellPages_AllRoutedToPageRoots` 通过）。
3. `CapturePage` / `TxnWorkbenchPage` / `FilterBar` / `CommandPalette` / `WorkbenchChrome` 均以视图模型构造，窗口关闭后 `Dispose()` 释放绑定。
4. 组合根可解析 `ShellChromeViewModel`、`CaptureWorkbenchViewModel`、`WorkbenchViewModels`、`ShellCommandService` 与 3 个新外壳契约；`UiServiceTests` 仍全绿。
5. 实机核对：三通道切换、命令面板打开 / Esc 关闭、功能坞开关、工具栏分组菜单 Popup、亮 / 暗主题切换（重建窗口后保留页面与状态）、强调色切换、查询行输入双向同步。

---

## 31. TKCode.Arc 组件库接入规范（`v3.10` 新增）

> 目标：界面**不自己造控件**。组件、主题、动效、图标统一由 [TKCode.Arc](https://github.com/AIDotNet/TKCode.Arc) 提供，我们只写 NetLens 业务语义控件与少量自研视图（协议树、字节查看器）。
> 实际依据版本：**`TKCode.Arc` 1.1.0**（MIT），要求 Avalonia `[12.1.5, 13.0.0)`；与本机锁定的 **Avalonia 12.1.6** 对齐（ADR-0002）。下文凡写 1.3.x / `[12.2.1,13)` 的段落均为**目标版本**，落地差异统一见 §31.10。

### 31.1 选型结论与依据

| 项 | 结论 | 依据 |
|---|---|---|
| 许可证 | ✅ 采用 | Arc 为 MIT，仅依赖 Avalonia（MIT）与自家 MIT 包，可与本项目 MIT 同包分发；无商业/OEM 授权（对齐主文档 §22） |
| 框架版本 | ⚠️ 有偏差 | 目标 Arc 1.3.x 要求 Avalonia `[12.2.1, 13.0.0)`；本机 NuGet 缓存仅有 **1.1.0**（要求 Avalonia ≥12.1.5），故锁定 12.1.6 + Arc 1.1.0，不能先升 Avalonia 13（ADR-0002） |
| AOT / 裁剪 | ✅ 可接受 | Arc 库自身声明 trimming/AOT compatible；本项目桌面 UI 仍**不裁剪、不 AOT**（主文档 §1.2 S4），Arc 只降低未来裁剪风险，不改变策略 |
| 组件规模 | ⚠️ 部分覆盖 | 1.1.0 实际提供 `Button`/`Input`/`Textarea`/`Combobox`/`Tabs`/`TabItem`/`Table`+`DataTableColumn`/`Badge`/`EmptyState`/`SearchField`；**无** `Card`/`Toast`/`DataGrid`/`Dock`/`PropertyGrid`/`Ribbon`/`Markdown`/`QrCode`，这些仍是自研或规划 |
| 主题与令牌 | ✅ 单一来源 | Arc 自带 token 系统（亮/暗、8 套强调色、整包主题），作为 §23.6 令牌在各端的**桌面实现**；令牌源仍是 `design/tokens/platform-tokens.json` |
| 动效 | ✅ 内建 | 弹簧引擎 + Full/Reduced/Off 三档，正好映射"减少动态效果"与低端降级（§30.5） |
| 版本纪律 | ⚠️ 需约束 | 30 个包同版本发布，必须整体锁定同一版本；1.x 起遵守 SemVer（破坏性变更只随大版本） |
| 体积/原生依赖 | ⚠️ 需约束 | `Terminal`/`Pdf`/`Audio`/`Video`/`Graphics3D` 带原生库或浏览器后端，首版**不引**（§31.2） |
| 移动端 | ⚠️ 有限采用 | `TKCode.Arc.Mobile` 仍为桌面手机框预览，未在真机验证；Android 端先用 Arc 桌面控件 + 令牌，不承诺 Mobile 包 |

### 31.2 包清单（引 / 按需 / 禁引）

| 类别 | 包 | 触发方式 | 说明 |
|---|---|---|---|
| 必引（唯一） | `TKCode.Arc` | 启动即载 | 1.1.0 单包：基础控件（`Button`/`Input`/`Textarea`/`Combobox`/`Tabs`/`Table`/`Badge`/`EmptyState`/`SearchField`）+ 主题与令牌 |
| 未引 | `Dock`、`AdvancedCharts`、`Foundation`、`Core`、`Icons.Lucide`、`Fonts`、`Blocks`、`Ribbon`、`Markdown`、`QrCode`、`Special`、`Themes.Corners` | — | 1.1.0 无对应包，或当前无需求/待体积评估；需要时按本节流程评估并同 PR 更新 §31.7 |
| 禁引（首版） | `Terminal`、`Pdf*`、`Audio*`、`Video*`、`Graphics3D*` | — | 原生库/许可证核对/体积成本，且当前无产品需求 |
| 禁引（待定） | `Workflow`、`Mobile`、`Highlighting`、`StreamMark.*`、`Themes.Pixel` | — | `Workflow` 待规则编排（M4+）再评估；`Themes.Pixel` 与令牌体系冲突 |

**必须**：在 `Directory.Packages.props` 中集中锁定 `TKCode.Arc*` 为**同一版本**，禁止逐包单独升级；新增 Arc 包必须在同 PR 更新本节与 §31.7 体积预算。
**必须**：按需包必须真的懒加载（面板触发），不得在启动路径 `UseArc*()` 里全部注册后再不用。

### 31.3 初始化与主题

```csharp
public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
    .UsePlatformDetect()
    .UseArc(arc => arc
        .UseArcControls()              // 组件 + 令牌 + 主题（1.1.0 无图标/字体分包）
        .WithTheme(theme => theme.Appearance(ArcAppearance.System)));
```

| 项 | 约定 |
|---|---|
| 外观映射 | `IThemeService.Appearance`（System/Light/Dark）→ `ArcAppearance.System/Light/Dark`；运行期切换调 `ArcTheme.Apply(...)`，不重建窗口 |
| 强调色 | 由 `design/tokens/platform-tokens.json` 的 `accent` 映射到最近的 `ArcAccentPreset`；映射不足时用 token 覆盖，**禁止**在控件上写死颜色 |
| 圆角/密度 | 桌面跟随 `IPlatformUiProfile`（§23.4），用主题参数与 `Themes.Corners` 表达 |
| 动效 | `MotionLevel.Full/Reduced/Off` ↔ Arc 三档；系统"减少动态效果"→ Reduced，低端/省电→ Off |
| 按需注册 | 1.1.0 为单包，无按需子包；后续引入按需包时在该面板首次打开时注册（对齐主文档 §16.7 T3），不在启动路径全量注册 |
| 失败降级 | Arc 初始化失败（版本不匹配、主题资源缺失）→ 回退内置 Fluent 主题与自绘控件，记 `UI-3001`，**不阻塞启动**（当前 `App.Initialize` 保留 `FluentTheme` 即为此兜底） |

**禁止**：在 `App.axaml` 里同时叠加多套第三方主题包；**禁止**：绕过 `IThemeService` 直接改 `Application.Current.Resources`。

### 31.4 需求 → Arc 控件映射

| NetLens 需求 | Arc 提供 | 差异与处理 | 归属 |
|---|---|---|---|
| 包列表（§7.1 `PacketListViewModel`） | `Table` + `DataTableColumn` | 1.1.0 无 `DataGrid`：序号升序锁定、500 ms 批量刷新、着色规则仍由 `Ui.TableList` 承担；接 Arc `Table` 前保持自研表格 | UI（暂自研） |
| 命令按钮 / 工具栏 | `Button`（`Variant`/`IsLoading`） | 图标按钮仍用 `Ui.Clickable` + 字形；Arc 按钮用于对话框与配置页 | UI |
| 目标条 / 过滤输入 | `Input` / `SearchField` | 过滤语法校验与错误定位仍由 `FilterBar` 提供 | UI |
| 页签（视图条 / 子标签） | `Tabs` + `TabItem` | 1.1.0 `SegmentedItem` 为 internal，模式选择改用 `Combobox` 或自研 `ViewBar` | UI |
| 状态徽标 | `Badge` | 归属统计徽标组合 `Badge` + 令牌着色 | UI |
| 空态 | `EmptyState` | 文案与插图走令牌与本地化；`Ui.Empty` 逐步替换 | UI |
| 协议详情 / 字节查看器（§24.2） | 无 | 1.1.0 无 `PropertyGrid`；协议树与 `HexView` 保持自研 | UI（自研） |
| 统计图表（§26.4） | 无 | 1.1.0 无图表包；统计页用自研条形/表格 | UI（自研） |
| 通知 / Toast | 无 | 1.1.0 无 `Toast`；通知走 `INotificationService` 历史 + 状态栏呈现 | UI（自研） |
| 模态与对话框 | `Button` 组合 | 无 `Modal`：`DialogService` 用 `Window` + Arc `Button`；页面不直接弹窗 | UI |
| 工作台面板坞（§26.3） | 无 | 无 `Dock`：面板由 `IPanelService` 管注册与显隐，几何用固定布局 | UI（规划） |
| 移动配对二维码（§23.5） | 无 | 无 `QrCode` 包，延后到移动伴侣里程碑 | UI（规划） |

**必须**：替换控件不得改变既有不变量——包表格的序号锁定、字节查看器的双表头与选区语义、通道隔离（§29）都按原规范执行。

### 31.5 边界与封装

**必须**：`TKCode.Arc*` 引用只允许出现在 `NetLens.UI`（当前无 `NetLens.UiKit` 工程）；`Kernel`/`Kernel.Boundary`/`Modules.*`/`Services`/`App` 一律禁止（ArchTest 断言 csproj 依赖闭包）。
**必须**：语义化控件由 `NetLens.UI` 内的 `Ui`（`Text`/`Clickable`/`Card`/`TableList`/`Empty`/`ProtoTag`/`OwnerTag` 等）+ `UiTheme` 令牌提供，内部可用 Arc 组合；页面只用 `Ui.*`，不散落 Arc 命名空间。
**必须**：ViewModel 不感知 Arc 类型（§30.2）；控件映射只发生在视图（C# 控件树）层。
**禁止**：把 Arc 控件当契约传进应用层（例如用例参数里出现 `DataGrid`/`Control`）。
**禁止**：在 `NetLens.UiKit` 里放业务规则；它只做外观与交互封装。

### 31.6 升级与兼容

| 场景 | 做法 |
|---|---|
| Arc 常规升级 | 独立 PR：只改 `Directory.Packages.props` 一处 → `dotnet restore --locked-mode` → headless 快照 + 工作台冒烟（§30.8）→ 摘录 CHANGELOG 迁移项进 PR |
| Avalonia 升级 | 先确认 Arc 支持区间（1.1.0 为 `[12.1.5, 13.0.0)`）；Avalonia 升 13 必须等 Arc 发版，禁止混用 |
| 控件替换（自研 ↔ Arc） | 保留原语义与验收用例；替换 PR 必须附前后截图与包表格滚动帧率对比 |
| 回退 | Arc 引入问题时可整体回退到"令牌 + 自研控件"基线（§31.7 体积余量即为此留） |

**必须**：任一 Arc 包版本不一致时 CI 直接失败（`dotnet list package` 断言脚本）。

### 31.7 体积与性能预算（`v3.10` 增量）

| 项 | 预算 | 说明 |
|---|---|---|
| `TKCode.Arc`（单包） | ≤ 3 MB | 计入主文档 §1.1「桌面端精简版 ≤18 MB」；实测后回填，超支需写明替代方案 |
| 动效默认档 | 桌面 Full，移动 Off | 低端机（`PlatformCapabilities` 判定）自动 Off |
| 包表格吞吐 | 10 万行滚动 ≥60 fps | 虚拟化 + 批量替换，禁止逐行 `Insert` |
| 主题切换 | ≤100 ms | 不重建窗口、不重载图标集 |

**必须**：`eng/measure-size.ps1` 增加 Arc 程序集分组；超预算 10% 按主文档 §1.1 口径追写原因与替代方案。
**应该**：`DataGrid` 的单元格模板保持轻量（不嵌套多层容器），颜色/画笔用令牌静态资源而非每行新建。

### 31.8 失败、降级与事件码

| 场景 | 处理 | 码 |
|---|---|---|
| Arc 初始化/主题资源缺失 | 回退 Fluent 主题与自绘控件，界面可用，提示"外观已降级" | `UI-3001` |
| 按需包加载失败（Dock/图表） | 该面板降级为紧凑自绘视图（表格→列表、分栏→固定布局） | `WKS-2001` |
| 图标字形缺失 | 显示占位字形，不抛异常 | `UI-2001` |
| 布局 JSON 损坏 | 回退默认布局并提示重置 | `WKS-2001` |
| 模型版本不兼容（Arc 与 Avalonia 区间不符） | 启动即失败并给出可复制版本信息（不静默降级到不可用状态） | `UI-3001` |

### 31.9 验收清单（`v3.10`）

1. `Directory.Packages.props` 中 `TKCode.Arc` 只有一个版本（1.1.0）；构建无版本冲突告警。
2. ArchTest：`Kernel`/`Modules.*`/`Services`/`App` 对 `TKCode.Arc*` 引用 **0 处**。
3. 主题三态切换经 `IThemeService.ApplyAsync` 生效且不重建窗口（系统"减少动态效果"另见 §30.5）。
4. 包表格 10 万行滚动帧率达标。
5. 体积实测回填 §31.7 与主文档 §1.1，超支项已写明替代方案。
6. Arc 初始化失败时回退 Fluent 主题仍可操作（`UI-3001` 记日志，不阻塞启动）。

### 31.10 落地现状与原型映射（`v3.23` 补记，`v3.24` 续记，`v3.49` 续记）

| 项 | 现状 | 说明 |
|---|---|---|
| 版本 | `TKCode.Arc` **1.1.0**（Avalonia 12.1.6） | 与 §31 目标 1.3.x 不同：本机缓存仅有 1.1.0，且 1.3.x 要求 Avalonia ≥12.2.1；偏差见 ADR-0002 |
| 已用控件 | v3.22 初版：`Button`/`Input`/`Textarea`/`Combobox`/`Tabs`/`Table`+`DataTableColumn`/`Badge`/`EmptyState`；v3.23 重写后：原生 Avalonia 控件 + `UseArc` 主题（见「控件现状」行） | 1.1.0 无 `Card`/`Toast`，`SegmentedItem` 为 internal，模式选择改用 `Combobox` |
| 主题 | `UseArc(...WithTheme(Appearance=System))` + 保留 `FluentTheme` | 冒烟未发现双主题冲突；冲突时移除 Fluent 并回写 ADR-0002 |
| 已落地页面（`v3.23`，`v3.43` / `v3.51` / `v3.57` 续记） | `ShellViewModel.ShellPage` 9 页 | 抓包工作台·网卡（`CapturePage` 四视图）/ 应用抓包、Web 抓包（`TxnWorkbenchPage` 四视图）/ 归属诊断（`DiagPage`）/ 微信与小程序（`WeChatPage` 工作台：授权门控 / 导入解包 / 产物文件只读预览）/ 会话管理（`LibraryPage`）/ 协议工具箱（`ToolboxPage`）/ 面板工作台（`PanelWorkbenchPage`，v3.43）/ 配置中心（`ConfigPage`）；外壳 `MainWindow` + `Ui`/`UiTheme` 控件工厂与令牌；分析层 `TrafficAnalysis` 纯函数（对齐 `nic-analysis.js`/`txn-analysis.js`） |
| 归属诊断页（`v3.57`） | `DiagPage` + `AttributionDiagnosticsViewModel` | 服务诊断区：6 组件状态标签（Npcap / ETW / WinDivert / 系统连接表 / 应用目录 / Flow 过滤模式）、未归属率 / 流归属表 / 范围外丢弃 / 未解析丢弃 / ETW 兜底 / 保留与 Pending 溢出 6 计数格、建议列表；流归属表 TopFlows 表（流键 / PID / 实例 / 来源 / 置信度 / 更新）；工具栏「刷新诊断 / 导出诊断包（.json 保存对话框）/ 组件指南（提示弹窗）」与状态文本；进入页面自动刷新，`CaptureScopeChanged` / `CaptureStateChanged` 只跟踪会话并提示刷新；WinDivert 未接入与 `PendingOverflows` 恒 0 如实呈现 |
| 应用选择器（`v3.58`） | `AppPickerDialog` + `AppPickerViewModel` | 模态对话框：搜索 / 选项（含系统应用、含后台应用、仅前台窗口、包含子进程、包含未来新实例）/ 排除列表 / 多选候选列表（两行：名称 + 实例数与系统·管理员·有窗口标签；发布者 + 路径）/ 状态与摘要 / 取消与确定；「仅前台窗口」切换即按窗口过滤刷新，「含后台应用」关闭时本地仅显示有窗口候选并提示近似口径 |
| 应用抓包目标条（`v3.59`） | `CaptureTargetsBarViewModel` + `AppChipVm` | chips（名称 / 固定实例与 PID / 身份目标标注 / 移除）+「含子进程」开关 + 「含未来实例：开/关」独立 chip（选中态高亮）+ 归属统计与未归属率警告；开关经 `ToggleFutureInstancesAsync` 归一当前范围（开 = 按应用身份、关 = 按当前运行实例固定），无运行实例整体拒绝并提示，不持久化 |
| 网卡增减热更新（`v3.98`） | 目标条网卡 chips | 抓包中点击 chip 直接热增删该采集源（`ToggleInterfaceDuringCaptureAsync` → `UpdateCaptureInterfacesUseCase` → `AddCaptureInterfaceAsync` / `RemoveCaptureInterfaceAsync`），成功状态行回显「已加入 / 已移除采集网卡：名称 · 会话 N · 已有包与序号不变（当前 M 张）」，失败回滚选中态并回显原因；抓包中最后一张不可取消；未抓包 / 应用模式仍只改启动前多选 |
| 控件现状（`v3.23`） | 原生 Avalonia 控件树 + Arc 主题初始化 | `Program.BuildAvaloniaApp` 调 `UseArc(...WithTheme(Appearance=System))`；视图全部用 C# 构建（`Ui.cs`），未使用 Arc 的 `Table`/`Tabs`/`Badge` 等控件；§31.4 需求→控件映射仍为规划 |
| 字节查看器（`v3.27`，`v3.36` 续记，`v3.120` 续记） | 网卡通道页 / 会话管理页为独立窗口 `PacketDetailWindow` 的「协议树 / 字节」双页签（应用 / Web 工作台详情坞与面板工作台 `detail` / `packet` 仍内嵌复用 `DetailDock`） | `DetailDock` 重写：切到「字节」按需经 `GetPacketHexUseCase` 读取当前包（`HexDumpFormatter` 16 字节/行，偏移 + Hex + ASCII）；复制按钮按页签复制详情或字节；`v3.29` 起选区备注（`INoteStore` / `ManagePacketNotesUseCase` + 底部 chips 与编辑条），`v3.30` 起协议分区色带同时作用于 Hex 列与文本列，`v3.31` 起逐字节悬停提示（`TryByteAt` + `ToolTip`），`v3.32` 起填充区色带（按网络层声明长度切 `Padding`），`v3.34` 起行内备注下划线（`HexDumpFormatter.Marks` + 下划线画笔），`v3.35` 起备注删除（chip `×`，`BIN-1005`）与 `PacketNoteChanged` 增量刷新，`v3.36` 起按窗口分页（`offset` + 「◀ 窗 / 窗 ▶」，单窗仍 4096 B），`v3.39` 起跨窗备注跳转（锚点为绝对偏移，点 chip 自动翻到目标窗），`v3.43` 起自绘 `HexTextView` 按可见行真虚拟化渲染（`HexViewLayout` 纯函数负责可见行 / 命中 / 色带·备注·选区切分）；`v3.120` 起通道页与会话管理页改由独立窗口承载（主界面不再内嵌详情坞），并由 `UiDetailMemory` 记忆上次会话 / 包 / 窗口开关供启动恢复 |
| 追踪流窗口（`v3.24`） | `FollowStreamWindow` + `FollowStreamViewModel` | 通道工具栏 / 菜单栏「追踪流」按当前会话打开（网卡 / 应用取抓包会话，Web 取库会话）；左侧流摘要列表（`ListFlowsUseCase`），右侧 `FollowFlowUseCase` 重组文本或「Hex 转储」切换、复制、刷新 |
| 显示过滤输入（`v3.24`） | `FilterBar` 表达式输入 + 应用 / 清除 | 位于筛选栏最左（chips 之前），回车或「应用」提交；网卡 / 应用通道走 `CaptureViewModel.ApplyDisplayFilterAsync`（查询层过滤并重查包表，`PollAsync` 沿用已生效表达式），Web 通道走 `MainViewModel.FilterExpression` / `ApplyFilterAsync`；表达式非法时保留上次生效结果并回写「失败：」状态 |
| 界面服务（`v3.25` 落地 / `v3.26` 起接线） | §30.3 的 13 个契约与实现已落地，12 个已接线 | `src/NetLens.UI/Services/UiServiceContracts.cs`（无 Avalonia）+ `UiServices.cs`（Avalonia 实现 + `UiServices` 聚合）；`AppComposition.RegisterUiServices` 显式注册。已接线：`IUiDispatcher`（三处工作台 `_posted` 去抖）、`IClipboardService`（主窗口 / 追踪流复制）、`INavigationService`（左侧导航）、`IFilePickerService`（会话管理导入 / 导出「浏览」）、`IShortcutService`（4 个手势 + 启动冲突告警）、`IDialogService`（抓包中清空确认）、`INotificationService` + `IUiErrorPresenter`（状态栏右侧通知位）、`IShellBusyService`（导入 / 导出）、`IThemeService`（配置中心外观三档）、`ILocalizationService`（壳级标题 / 确认文案）、`IPanelService`（工作台面板注册 / 显隐 + 配置中心开关，v3.43 起 `DockWidth` / `Layout` 直读 Kernel `WorkspaceLayoutService`）；未接线：`IOverlayService`（右键菜单 / 抽屉尚无宿主） |
| 代理与 HTTP/2（`v3.49`） | 抓包页代理端口 + 代理/系统代理开关 + 安装根证书；会话模式筛选 | `CaptureViewModel.ProxyEnabled/ProxyPortText/SystemProxyEnabled/InstallCertificateAsync`，`MainViewModel.SessionModeFilter/SessionModeCounts`；会话管理页增模式 chips 与「模式」列；结束状态追加代理明文摘要（含 HTTP/2 连接/事务） |
| 原型边界 | `docs/ui-prototype/` 仅作交互原型 | 正式实现是 `NetLens.UI` 的 9 个页面 + 对应 ViewModel，HTML 不再演进；§26.4 的 22 面板全部已有真实内容（含解码器 / 取值器 / 发送器 / HTTP 发送器 / 4 个规则面板 / API / MCP / 更新 / AI Provider / WebHook / 转发器） |

**必须**：此后新增界面能力先补 ViewModel 与用例，再改 `NetLens.UI`；不得把 HTML 原型当作交付物。

---

## 32. 微信与小程序工作台（`v3.11` 新增）

> **落地现状（v3.51）**：当前实现为「合规确认 → 包导入/解包 → 产物文件只读预览/删除」工作台子集（`WeChatPage` / `WeChatViewModel`，对应 CLI `wx`）；§32 中的环境探测、流量/源码/关联四页签、解码侧栏、手动画像/跨版本对比/存储面板仍按规范为规划，落地差异以本节与主文档 §4.20 / §6.1 为准。

> 架构集成见主文档 §30，协议/格式/合规细节见《[微信与小程序抓包解包解码.md](./微信与小程序抓包解包解码.md)》。本节只规定**界面结构、交互、状态与验收**；实现遵循 §30（MVVM + 13 个界面服务）与 §31（TKCode.Arc）。

### 32.1 入口与导航

| 项 | 规则 |
|---|---|
| 主导航 | 在三通道页（抓包工作台 = 网卡、应用抓包、Web 抓包）与归属诊断之后新增一页「**微信与小程序**」；它是**一个页面四个页签**，不是第四条抓包通道（不改变 §29 的 CH1–CH25 三通道不变量） |
| 页签 | `流量`（复用应用通道会话与包列表 + 微信徽标列）、`小程序包`、`源码`、`关联`；页签状态存 `state.wxTab`，与通道状态互不影响 |
| 模块门控 | M23 未加载/被禁用：导航项隐藏；若从命令面板或深链进入，显示占位说明「微信/小程序模块未启用」并提供启用入口（不报错） |
| 合规门控 | 未同意授权：页面只显示「使用前确认」授权页，不渲染任何环境/包/流量数据；撤回授权后立即回到授权页并清空视图缓存 |
| 深链 | `?page=wechat&wx=flow（或 packages / source / links）`；`?wx=packages&pkg=<id>`；`?wx=source&pkg=<id>&file=<urlencoded>`；与既有 `?page=` 解析共用一份路由表 |
| 状态隔离 | 切换页签不停止抓包、不清空流量；切换通道不影响微信页签；只读历史会话仍按 §29.5 只读门禁处理 |
| 存储与清理入口（v3.12） | 环境条「存储」按钮打开 `MiniProgramStorageDialog`（`MiniProgramStorageViewModel`）：包数/产物/缓存用量、逐包删除（二次确认，级联清理产物与关联）、清空解码缓存、保留策略（最大包数 / 最长保留天数 / 缓存上限）；删除当前选中包后回到空态 |

### 32.2 页面结构（环境条 + 四页签 + 解码侧栏）

| 区域 | 内容 | 组件 | 说明 |
|---|---|---|---|
| 环境条（常显） | 微信版本、进程角色徽标（主进程 / 小程序渲染 / 应用宿主 / 辅助）、能力徽标（应用抓包 / TLS 解密 / MMTLS 仅元数据）、合规状态（已授权 / 未授权）、刷新按钮、**存储按钮（v3.12）** | `WeChatEnvironmentViewModel` + `TargetBar` 风格条 | 探测 ≤300ms；失败显示「重试」与「手动指定路径/进程」；徽标文字化，不只靠颜色；存储按钮打开 §32.1 存储面板 |
| 页签 `流量` | 复用应用工作台表格列（时间/进程/方法/协议/主机/路径/状态/大小/归属）+ 微信列（类型徽标：`MMTLS` / `小程序` / `TLS` / `未知`；解密状态：已解密 / 未解密 / 仅元数据） | 既有 `PacketListView` + `PacketRowDto` 加性字段（`WxKind`、`WxAppId`、`WxVersion`、`WxDecryptState`） | 不新增第二套包列表；行点击 → 右侧解码面板；MMTLS 行**不显示**「解密」按钮 |
| 页签 `小程序包` | 工具条（发现、导入文件、导入目录、解包、导出、删除）+ 包列表（名称/appid/版本/格式/来源/大小/状态/时间/错误）+ 进度区 | `MiniProgramPackageViewModel` + `DataGrid`/列表 + `ProgressBar` | 格式徽标 `wxapkg` / `V1MMWX` / `DevTools`；`V1MMWX` 缺 appid 时行内输入（校验 `^wx[0-9a-f]{16}$`） |
| 页签 `源码` | 左：文件树（类型图标/着色、展开、搜索）；右：`CodeViewer`（行号、原文/解码切换、查找、复制）；工具栏「对比…」（v3.12）；下：`清单`（页面/组件/分包/API/域名）与 `风险`（`WX-R01`… 列表，点击定位文件行） | `MiniProgramSourceViewModel` + `CodeViewer`（`NetLens.UiKit` 共享控件，虚拟化行渲染） | 只读文本渲染，不执行脚本、不加载外部资源；大文件底部提示「已截断，仅显示前 1 MB」 |
| 对比视图（v3.12） | 选另一已解包包 → 顶部摘要（新增 / 删除 / 修改 / 未变 + 总大小变化）→ 差异列表（路径、类型、变更、`+行/-行`、大小变化）；点击差异项跳到该文件；二进制只显示大小变化 | `MiniProgramSourceViewModel`（Diff 区）+ `MiniProgramDiffDto` | 只读；两侧包都须已解包；差异项默认前 500 条并提示截断；不修改任何一侧 |
| 页签 `关联` | 分组表（appid / 版本 / 小程序名 / 请求数 / 已关联 / 页面路由）+ 未关联提示 +「关联本会话」按钮 | `WeChatWorkbenchViewModel`（Links 区） | 未解密请求不入关联；点击 appid 跳到源码页对应包 |
| 解码侧栏 | 选中流量行后出现：层列表 chips（编解码器 + 成功/失败 + 字节变化）、视图切换（文本 / Protobuf 树 / XML / Hex）、密钥来源、未解密原因、加载 Key Log 按钮 | `WeChatDecodeViewModel` + 既有 `HexView`/树控件 | 密钥来源只显示「NSS Key Log / 未加载」；不显示密钥内容；MMTLS 显示「不可解密（协议设计）」而非错误 |

### 32.3 关键流程交互

| 流程 | 步骤与反馈 |
|---|---|
| 首次授权 | 进入页面 → 模态 `WeChatConsentDialog`：标题「使用前确认」；正文四条（仅自有/授权目标；本地处理；不破解 MMTLS、不绕过证书固定；只读解包、不重打包、不执行代码）；按钮「同意并继续」/「取消」。取消 → 停留授权页；同意 → 写 `consent_v1` 并加载环境 |
| 环境探测 | 进入页面自动探测一次；加载中显示骨架条；无微信 → 空态「未检测到微信客户端」+「手动导入小程序包」；能力缺失（无应用抓包）→ 环境条 warning chip + 「查看归属诊断」链接 |
| 预设抓包 | 环境条右侧按钮组：`抓取小程序`（`miniprogram`）/ `抓取主进程`（`main`）/ `全部子进程`（`all-children`）→ 复用应用抓包确认（含包含子进程/未来实例选项）→ 启动后自动切到 `流量` 页签；顶部提示条常显「微信自有流量为 MMTLS，仅显示元数据」 |
| 导入与解包 | 导入后包行出现（状态=已发现）→ 点「解包」：`V1MMWX` 且 appid 未知 → 行内输入框 + 格式校验；解包中显示阶段/百分比/取消；成功 → 状态=已解包并自动可看源码；失败 → 行内错误徽标 + 建议文案（`WX-3002`：检查 appid 或确认微信版本；`WX-3004`：包内含不安全路径已中止；`WX-3005`：磁盘/配额不足） |
| 源码查看 | 点击文件 → 内容区加载（≤100ms/1MB）；JS 默认「解码后」，可切「原文」；`Ctrl/⌘+F` 查找并高亮；风险项点击 → 展开树并定位到文件行；「导出」打开目录选择器（默认脱敏片段） |
| 载荷解码 | 点击流量行 → 侧栏自动执行 `auto` 解码链（≤200ms）；层 chips 可点击查看该层输入/输出摘要；切换文本/Protobuf 树/XML/Hex；未解密显示原因 +「加载 Key Log」按钮（只打开文件选择器） |
| 关联 | 点「关联本会话」→ 进度（≤500ms/万条）→ 分组结果；点击分组跳到源码页；未关联数 >0 时显示「为什么没关联」提示（未解密/非小程序请求/未导入对应包） |
| 手动画像覆盖（v3.12） | 解包对话框「高级：手动指定格式画像」折叠项 → 选择/粘贴 `WxapkgFormatProfile`（JSON）→ 实时字段校验（魔数/头长度/KDF 参数/偏移）→ 确认后解包；成功行显示「手动画像」徽标；校验失败字段级报错且不开始解密；不绕过路径/配额拒绝 |
| 跨版本对比（v3.12） | 源码页签点「对比…」→ 选择另一已解包包（未解包项置灰并提示）→ 进度 → 差异列表；`IncludeUnchanged` 开关显示未变文件；点击差异项定位文件行；「关闭对比」回到单包视图 |
| 存储与清理（v3.12） | 环境条「存储」→ 面板显示包数 / 产物 / 缓存用量与逐包条目 → 删除单包：二次确认（提示不可恢复、将清理产物与关联）→ 执行 → 列表与用量刷新；「清空缓存」立即生效；修改保留策略 → 保存 → 重启后保持 |

### 32.4 状态、空态与错误文案

| 状态 | 触发 | 表现（文案要点） |
|---|---|---|
| 未授权 | 首次/撤回后 | 授权页；不显示任何包/流量；按钮「同意并继续」/「取消」 |
| 模块未启用 | M23 缺失/禁用 | 占位说明 + 「启用模块」入口；不显示重试 |
| 未检测到微信 | 探测无结果 | 空态 + 「手动导入小程序包」/「指定微信目录」 |
| 无包 | 包页签为空 | 空态 + 「发现本机小程序」/「导入文件」 |
| 解包中 | 任务运行 | 行内进度条 + 阶段文案（解密/读取索引/解包/生成清单/扫描）+ 取消 |
| 解密失败 | `WX-3002` | 行错误徽标 + 原因 + 建议（appid 不符 / 格式变体未支持） |
| 结构非法 | `WX-3003` | 行错误徽标 + 「不是有效的 wxapkg 或文件已损坏」 |
| 危险路径 | `WX-3004` | 行错误徽标 + 「包内含不安全路径，已中止解包」 |
| 配额/IO | `WX-3005` | 行错误徽标 + 「磁盘空间不足/超出配额」+ 重试 |
| 解码不支持/截断 | `WX-2004` | 侧栏/内容区提示 + 切换 Hex/原文可用 |
| 未解密（MMTLS） | 选中 MMTLS 行 | 「MMTLS 已加密 · 仅元数据」说明；无解密入口 |
| 未解密（固定/握手失败） | 选中固定证书行 | 原因 + 「加载 Key Log」入口；不提供绕过按钮 |
| 无关联 | 关联结果为空 | 「未发现可关联的小程序请求」+ 说明条件 |
| 画像校验失败（v3.12） | 高级画像字段非法 | 字段级错误（魔数/头长度/KDF/偏移）+「不开始解密」；可恢复默认画像重试 |
| 对比不可用（v3.12） | 仅一个包或对方未解包 | 选择器中未解包项置灰 + 提示「请先解包后再对比」；无差异时显示「两个包内容一致」 |
| 存储为空（v3.12） | 无已存包 | 空态 +「去导入」；仍显示缓存用量与「清空缓存」 |
| 删除失败（v3.12） | IO/占用/权限 | 行内错误 + 原因（保留原状，不半删）+ 重试 |

### 32.5 视觉与美化规范

| 项 | 规则 |
|---|---|
| 令牌 | 只用 §23.6 设计令牌与语义色（`accent`/`success`/`warning`/`danger`/`muted`/`surface`），**不新增主题、不硬编码色值**；亮/暗两套自动跟随 |
| 徽标语义 | `MMTLS` = 中性（`muted` 底 + 文字，**不报警**，避免误导为错误）；`小程序` = `accent` 浅底；`已解密` = `success`；`未解密` = `warning`；`失败` = `danger`；`V1MMWX` = `accent` 描边；`wxapkg` = 中性描边 |
| 代码查看器 | 等宽字体、行号、只读语法着色（JS/JSON/WXML/WXSS 四套配色随主题）；虚拟化行渲染（10 万行可滚动）；不引入 Monaco/CodeMirror 等大体积编辑器（§31 预算） |
| 文件树 | 缩进 16px、16px 类型图标、长路径中间省略（保留文件名）；展开状态随包记忆（会话内） |
| 动效 | 页签切换/进度/徽标出现遵循 §23.6 三档动效；系统「减少动态效果」时禁用位移与淡入 |
| 密度 | 桌面沿用紧凑/标准两档；移动端只提供「包列表 + 只读源码/清单」子集（抓包/解包/导出禁用并说明需桌面或远程 CoreHost） |
| 排版 | 环境条单行不换行（窄屏折成两行）；表格列宽：包名弹性、状态/格式固定；解码侧栏默认 360px，可拖拽 320–480px 并持久化 |

### 32.6 可访问性与键盘

| 项 | 规则 |
|---|---|
| 键盘 | 页签 `←/→` 切换；树 `↑/↓/←/→` 展开/折叠；内容区 `Ctrl/⌘+F` 查找、`F3/Shift+F3` 下一处/上一处；`Esc` 关闭对话框/退出查找；所有操作可 Tab 到达 |
| 焦点 | 焦点环清晰可见；打开对话框/侧栏后焦点入内，关闭归还触发元素 |
| 语义 | 徽标带文字（颜色非唯一表达）；图标按钮有可读名称；进度条有 `aria-valuenow`/阶段文本 |
| 对比度 | 正文与徽标文字对比度 ≥4.5:1（亮/暗均验）；`MMTLS` 中性徽标不使用低对比灰字 |

### 32.7 事件码与失败降级（UI 侧）

| 事件码 | UI 表现 |
|---|---|
| `WX-2005` | 未授权/配额：授权页提示或操作被拒 toast + 行内提示；不排队重试 |
| `WX-1004`（附 `override`） | 使用手动画像解密成功：包行显示「手动画像（profileId）」中性徽标，不报警；不显示密钥材料 |
| `WX-2001` / `WX-2002` | 解码侧栏显示「未解密原因」+ 加载 Key Log 入口（`2001` 无匹配；`2002` 固定/握手失败） |
| `WX-2004` | 解码侧栏/内容区显示「不支持或已截断」，可切 Hex/原文 |
| `WX-3001` | 环境探测失败：环境条错误态 + 重试 + 手动指定 |
| `WX-3002` / `WX-3003` / `WX-3004` / `WX-3005` / `WX-3006` | 包行错误徽标 + 建议文案；不阻塞其他包与流量页签 |
| `UI-*` | 沿用 §30.7（主题/导航/剪贴板/文件选择失败提示） |

> UI 不直接访问 M23 模块或 `IWeChatPackageStore`；所有数据经应用层用例与只读 DTO（§30 W11、R25）。

### 32.8 验收清单（`v3.11`，v3.12 增补）

1. 导航出现「微信与小程序」；M23 禁用时入口隐藏，深链进入显示占位说明而非报错。
2. 未授权只显示授权页；取消后不显示任何数据；同意后环境条出现；撤回后回到授权页并清空缓存。
3. 环境条显示版本/进程角色/能力徽标；无微信时为空态 + 手动导入入口；无应用抓包能力时给出诊断链接。
4. 预设抓包启动后自动切到 `流量` 页签；MMTLS 行标「已加密 · 仅元数据」且**无**解密按钮；不出现「可解密 MMTLS」类文案。
5. 小程序 HTTPS 解密成功行显示已解密 + 小程序徽标；固定证书行显示未解密原因；「加载 Key Log」只打开文件选择器，界面不显示密钥。
6. `V1MMWX` 包缺 appid 时行内输入并校验格式；错误 appid → `WX-3002` 行错误 + 建议；正确 → 解包成功并出现源码树。
7. 解包进度可取消；取消后状态正确且无半成品提示；错误码文案与 §32.4 一致。
8. 源码树按类型显示图标；JS 解码/原文切换正常；查找高亮；大文件截断提示出现。
9. 风险项点击定位文件行；全程不加载脚本引擎/WebView（进程与依赖检查）。
10. 关联页显示分组与未关联数；点击 appid 跳到源码页对应包。
11. 键盘全流程可达、焦点可见；亮/暗主题 × 三档动效下布局不破；正文/徽标对比度达标。
12. 手动画像：解包对话框「高级」填写画像 → 校验失败给出字段级错误且不开始解密、无输出；成功解包后包行显示「手动画像」徽标；路径/配额拒绝仍生效。
13. 对比：源码页签「对比…」选择另一已解包包 → 显示新增/删除/修改计数与行数增减；点击差异项跳到文件；二进制项只显示大小变化；未解包项置灰并提示。
14. 存储：环境条「存储」→ 显示包数/产物/缓存用量；删除单包二次确认并级联清理；清空缓存后缓存用量归零；保留策略保存后重启保持。
15. 原型同步（v3.13 已补齐）：`docs/ui-prototype/netlens-ui-platforms.html`（v3.9）增 `?page=wechat` 视图（授权页 / 环境条 / 流量 + 解码侧栏 / 小程序包 / 源码 + 对比 / 关联 / 存储面板 / 手动画像）与 `tests/wechat.check.js` 自检；`node tests/wechat.check.js` 69 条断言通过。

### 32.9 状态机与关键流程（v3.12）

**顶层状态机**（`WeChatWorkbenchViewModel`）：

```
未授权 ──同意──▶ 环境探测中 ──成功──▶ 工作台(流量)
  ▲                 ├─无微信──▶ 空态(手动导入)
  │                 └─失败────▶ 错误态(重试/手动指定)
  └──撤回/清缓存────┘
工作台(小程序包) ──导入/发现──▶ 已发现 ──解包──▶ 解包中 ──成功──▶ 已解包
                                   │              └─失败──▶ 失败(错误码+建议)
                                   └──删除(确认)──────────────────▶ 空态
已解包 ──▶ 源码 / 清单·风险 / 对比(需第二个已解包包) / 关联 / 导出
工作台 ──存储──▶ 存储面板 ──删除(确认) / 清缓存──▶ 已清理(刷新用量)
```

**关键状态与允许动作**：

| 状态 | 允许动作 | 禁止动作 |
|---|---|---|
| 未授权 | 同意、取消、离开页面 | 探测环境、抓包、导入、解包、关联（不渲染任何数据） |
| 环境探测中 | 取消、切换页签 | 解包、解码（等待探测结果） |
| 工作台（撤回授权后） | 重新授权 | 读取旧缓存（撤回即清） |
| 已发现 | 解包（含高级画像覆盖）、删除 | 源码查看、对比（未解包不可用） |
| 解包中 | 取消 | 再次解包、删除、对比 |
| 已解包 | 源码、清单/风险、对比、关联、导出、删除 | 修改包内容、重打包 |
| 失败 | 重试、改 appid/画像后重试、删除 | 源码查看（无产物） |
| 存储面板 | 删除单包（二次确认）、清缓存、保存保留策略 | 直接编辑 `wx_settings`、删除 `data/wechat/` 之外的文件 |

> 约束：任何状态切换不得停止抓包、不得清空 `流量` 页签；撤回授权或删除当前选中包时，对应缓存与视图必须同步清理（主文档 §30.3 W12、本节 §32.1 合规门控）。

---

## 25. 文档结束标记（UI 设计与交互）

> 本文档为 NetLens **UI 与交互规范**（v3.142），承载 §23 多平台与跨端 UI、§24 上下文菜单与包字节查看、§26 工作台信息架构与面板、§27 布局 / 会话 / 配置中心、§28 双模式抓包与协议自适应工具箱、§29 三通道隔离与工作台视图（CH1–CH25、`NIC-3001`/`NIC-3002`、`TXN-3101`/`TXN-3102`）、§30 UI 实现架构（MVVM · 13 个界面服务）、§31 TKCode.Arc 组件库接入、§32 微信与小程序工作台（v3.12 增补状态机与手动画像 / 对比 / 存储入口；v3.13 原型同步补齐）。
> 内核 / 模块 / 服务 / 应用层契约、日志与异常、许可证与依赖选型见《架构设计-v2-内核模块服务应用UI.md》§0–§22、§30；微信/小程序格式与合规细节见《[微信与小程序抓包解包解码.md](./微信与小程序抓包解包解码.md)》；若与其他文档冲突，以两侧文档各自的不变量（§21 / §29 / §30）为准。
> UI 实现契约（**描述层**）：`docs/ui-spec/`（入口 `README.md`；`manifest.json` 为机器可读清单；`node tools/ui-spec.js --check` 校验与原型一致）；UI 参考原型（**演示层，非实现依据**）：`docs/ui-prototype/netlens-ui-platforms.html`（v3.26，入口薄壳 + `css/` 8 个 + `js/` 31 个 + `tests/channels.check.js` / `toolbox.check.js` / `wechat.check.js` / `contrast.check.js` / `buttons.check.js` / `seq.check.js` / `surface.check.js` / `content.check.js`，零构建）；§32 微信工作台原型同步已补齐（验收第 15 项，`?page=wechat` 视图与 `tests/wechat.check.js`）。
