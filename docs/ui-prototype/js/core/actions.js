/* 动作路由：doPanelAction（面板内全部按钮/表格/对话框动作）
 * 拆分自 netlens-ui-platforms.html（v3.2 工程化）；按加载顺序共享全局作用域 */
function addRule(kind){
  const n = (RULE_DB[kind] || []).length + 1;
  const names = { intercept:'拦截规则 ' + n, modifier:'修改规则 ' + n, responder:'回复规则 ' + n, redirect:'重定向规则 ' + n, forwarder:'转发规则 ' + n };
  const row = { id:Date.now(), name:names[kind] || ('规则 ' + n), cond:'host contains example.com', on:false };
  if (kind === 'redirect') row.act = '127.0.0.1:8888';
  if (kind === 'modifier') row.act = 'replace';
  if (kind === 'responder') row.act = '200 text/plain';
  RULE_DB[kind].push(row);
  render();
  toast('已添加规则（默认未启用；空条件不可启用）');
}
/* v3.14：执行命令面板项（id 形如 page:apps / panel:composer / dialog:procs / act:theme） */
function runCmdk(id){
  state.cmdOpen = false; state.cmdQuery = ''; state.cmdIndex = 0;
  if (!id){ render(); return; }
  /* v3.15：记录最近使用（最多 5 条，命令面板顶部「最近使用」分组）；v3.16：同步写入 localStorage 跨刷新保留 */
  state.cmdRecent = [id].concat((state.cmdRecent || []).filter(x => x !== id)).slice(0, 5);
  saveCmdRecent();
  if (id.indexOf('page:') === 0){ setPage(id.slice(5)); return; }
  if (id.indexOf('panel:') === 0){
    state.dockPanel = id.slice(6); state.menuGroup = null; state.dockOpen = true; render(); return;
  }
  if (id.indexOf('dialog:') === 0){
    const d = id.slice(7);
    state.dialog = d;
    if (d === 'procs' && !state.procFetched) state.procFetched = clockNow();
    render(); return;
  }
  const a = id.slice(4);
  if (a === 'theme'){ cycleTheme(); return; }
  if (a === 'dock-open'){ state.dockOpen = true; render(); return; }
  if (a === 'dock-close'){ state.dockOpen = false; render(); return; }
  /* v3.15：命令面板扩展到更多常用动作——字节查看器 / 批量解码 / 挂机 / 重开 / 清空 / 列表显隐 / 会话新建·保存·导出 */
  if (a === 'bin'){
    const pid = PAGE_CHANNEL[state.page] ? (state.detailId != null ? state.detailId : (PACKETS[0] && PACKETS[0].seq)) : null;
    render();
    if (pid != null) openBin(pid, 'raw');
    else toast('请先在抓包工作台选择一条包，再打开二进制与文本视图');
    return;
  }
  if (a === 'txn-batch'){
    if (state.captureMode === 'nic'){ render(); toast('批量解码属于应用 / Web 通道'); return; }
    state.listTab = state.listTab === 'batch' ? 'packets' : 'batch'; render(); return;
  }
  if (a === 'capture-pause' || a === 'capture-restart' || a === 'capture-clear' || a === 'toggle-picker' || a === 'sess-new' || a === 'sess-save' || a === 'sess-export'){
    return doPanelAction(a, { dataset:{} });
  }
  if (a === 'capture-start' || a === 'capture-stop'){
    if (readonlySession()){ render(); toast('历史会话只读：请先新建会话再采集'); return; }
    state.capturing = a === 'capture-start';
    CHANNELS[state.captureMode].capturing = state.capturing;
    render();
    toast(MODE_LABEL[state.captureMode] + '通道' + (state.capturing ? '已开始采集' : '已停止采集'));
    return;
  }
  render();
}
function doPanelAction(act, el){
  const v = el.dataset.value, kind = el.dataset.kind, id = Number(el.dataset.id);
  /* v3.9：微信与小程序工作台动作统一由 js/pages/wechat.js 的 wxAction() 处理 */
  if (act.indexOf('wx-') === 0) return wxAction(act, el);
  switch (act){
    case 'panel':
      state.dockPanel = v;
      state.menuGroup = null;                                /* v3.5：选完即收起二级菜单 */
      state.dockOpen = true;                                 /* v3.12：网卡页功能坞为抽屉，选面板即展开 */
      render(); return true;
    /* v3.5：工具菜单开关（同时只展开一个分组） */
    case 'pmenu':
      state.menuGroup = state.menuGroup === v ? null : v;
      render(); return true;
    /* v3.5：应用页内叠开应用选择器（选择器并入应用抓包页，不再单独成页） */
    case 'open-picker':
      /* v3.13：应用选择统一走「系统进程」对话框（获取系统进程：单选 / 多选 / 全选） */
      state.page = 'apps';
      if (state.captureMode !== 'app') loadChannel('app');
      state.dialog = 'procs';
      if (!state.procFetched) state.procFetched = clockNow();
      render(); return true;

    case 'list-tab': state.listTab = v; render(); return true;
    /* v3.7 网卡工作台四视图（对齐 easytshark）：切视图重置子标签；v3.12 分类改左侧分组导航 */
    case 'nic-view':
      state.nicView = v; state.nicTab = 'all'; state.nicFlowFocus = null; state.nicPage = 1;
      render(); return true;
    case 'nic-tab': state.nicTab = v; state.nicPage = 1; render(); return true;
    /* v3.12：左侧分组导航项（数据包 / 通信会话 / 进程分析 / 统计分析） */
    case 'nic-nav': {
      const nv = el.dataset.view, nt = el.dataset.tab || 'all';
      state.nicView = nv; state.nicTab = nt; state.nicFlowFocus = null; state.nicPage = 1;
      render(); return true;
    }
    /* v3.12：过滤表达式查找 / 清空 / 快捷表达式 / 分页 / 字节面板开关 */
    case 'nic-find': {
      state.nicPage = 1; render();
      const q = state.nicQuery.trim();
      const n = nicQueryFilter(workPkts(), q).length;
      toast(q ? '过滤表达式「' + q + '」命中 ' + n + ' 条（仅影响显示，不改序号）' : '未填写过滤表达式：显示全部 ' + workPkts().length + ' 条');
      return true;
    }
    case 'nic-query-clear': state.nicQuery = ''; state.nicPage = 1; render(); return true;
    case 'nic-query-chip':
      state.nicQuery = state.nicQuery.trim().toLowerCase() === v ? '' : v;
      state.nicPage = 1; render(); return true;
    case 'nic-page': state.nicPage = Math.max(1, Number(v) || 1); render(); return true;
    case 'nic-inspect-toggle': state.nicInspect = !state.nicInspect; render(); return true;
    case 'dock-open': state.dockOpen = true; render(); return true;
    case 'dock-close': state.dockOpen = false; render(); return true;
    /* v3.14：命令面板（Ctrl/⌘+K）——键盘优先入口，参考 Linear / Raycast */
    case 'cmdk-open':
      state.cmdOpen = true; state.cmdQuery = ''; state.cmdIndex = 0; render(); return true;
    case 'cmdk-close':
      state.cmdOpen = false; state.cmdQuery = ''; render(); return true;
    case 'cmdk-run':
      runCmdk(v); return true;
    /* v3.13：应用 / Web 工作台对齐网卡——左侧分类导航 / 过滤表达式 / 分页 / 详情面板 / 批量解码 */
    case 'txn-nav': {
      const m = state.captureMode;
      state.wsView[m] = el.dataset.view;
      state.wsTab[m] = el.dataset.tab || 'all';
      state.txnPage = 1; state.wsFocus = null; state.listTab = 'packets';
      render(); return true;
    }
    case 'txn-find': {
      state.txnPage = 1; render();
      const q = state.txnQuery.trim();
      const n = txnQueryFilter(state.captureMode, workPkts(), q).length;
      toast(q ? '过滤表达式「' + q + '」命中 ' + n + ' 条（仅影响显示，不改序号）' : '未填写过滤表达式：显示全部 ' + workPkts().length + ' 条');
      return true;
    }
    case 'txn-query-clear': state.txnQuery = ''; state.txnPage = 1; render(); return true;
    case 'txn-query-chip':
      state.txnQuery = state.txnQuery.trim().toLowerCase() === String(v).toLowerCase() ? '' : v;
      state.txnPage = 1; render(); return true;
    case 'txn-page': state.txnPage = Math.max(1, Number(v) || 1); render(); return true;
    case 'txn-inspect-toggle': state.txnInspect = !state.txnInspect; render(); return true;
    case 'txn-batch': state.listTab = state.listTab === 'batch' ? 'packets' : 'batch'; render(); return true;
    /* v3.13：系统进程对话框（获取系统进程）——分组 / 重新获取 / 全选当前 / 全选全部 / 清空 */
    case 'proc-group': state.procGroup = v || 'all'; render(); return true;
    case 'proc-refresh':
      state.procFetched = clockNow(); render();
      toast('已重新获取系统进程：共 ' + APPS.length + ' 个（运行中 ' + APPS.filter(a => a.running).length + ' 个 · 原型示意）');
      return true;
    case 'proc-select-all': {
      const scope = el.dataset.value === 'all' ? 'all' : (state.procGroup || 'all');
      const list = procFilterList(scope === 'selected' ? 'all' : scope, state.procQuery, state.selectedApps);
      let added = 0;
      list.forEach(a => { if (state.selectedApps.indexOf(a.id) < 0){ state.selectedApps.push(a.id); added++; } });
      render();
      toast('已选中 ' + list.length + ' 个进程' + (added ? '（新增 ' + added + ' 个）' : '（均已在目标中）'));
      return true;
    }
    case 'proc-clear': state.selectedApps = []; render(); toast('已清空目标进程'); return true;
    /* 数据包行「查看会话」：跳到通信会话视图并高亮该条会话 */
    case 'nic-flow-open':
      state.nicView = 'flow'; state.nicTab = 'all';
      state.nicFlowFocus = el.dataset.key;
      render(); return true;
    /* 会话行：高亮并把右侧功能坞详情切到该会话首包 */
    case 'nic-flow-pick': {
      state.nicFlowFocus = el.dataset.key;
      const p = PACKETS.find(x => flowKey(x) === el.dataset.key);
      if (p){ state.detailId = p.seq; state.detailOpen = true; }
      render(); return true;
    }
    /* v3.8 应用 / Web 工作台四视图（FatbeansCreater / Reqable 方向）：按通道各存视图与子标签 */
    case 'txn-view': {
      const m = state.captureMode;
      if (!state.wsView[m]) return true;
      state.wsView[m] = v; state.wsTab[m] = 'all'; state.wsFocus = null;
      render(); return true;
    }
    case 'txn-tab':
      if (state.wsTab[state.captureMode] === undefined) return true;
      state.wsTab[state.captureMode] = v;
      render(); return true;
    /* 会话行：高亮并把详情切到该应用 / 域名的首个请求 */
    case 'txn-group-pick': {
      const m = state.captureMode, key = el.dataset.key;
      state.wsFocus = key;
      const p = PACKETS.find(x => (m === 'app' ? (x.app || 'unknown') : pktHost(x)) === key);
      if (p){ state.detailId = p.seq; state.detailOpen = true; }
      render(); return true;
    }
    case 'batch-toggle': {
      const i = state.batchSel.indexOf(id);
      if (i >= 0) state.batchSel.splice(i, 1); else state.batchSel.push(id);
      render(); return true;
    }
    case 'filter': state.filter[el.dataset.key] = v; render(); return true;
    case 'filter-clear-key':
      if (el.dataset.key) state.filter[el.dataset.key] = 'all';
      render(); return true;
    case 'filter-clear':
      state.filter = { dir:'all', proto:'all', method:'all', status:'all' };
      render(); toast('已清空筛选：恢复全部包显示（不改变序号）'); return true;
    case 'capture-start':
      if (readonlySession()){ toast('「' + curSession().name + '」是历史会话（只读）：请先新建会话再采集'); return true; }
      state.capturing = true; CHANNELS[state.captureMode].capturing = true;
      render(); toast('已开始' + MODE_LABEL[state.captureMode] + '通道采集（F5），其他通道状态不变'); return true;
    case 'capture-stop':
      state.capturing = false; CHANNELS[state.captureMode].capturing = false;
      render(); toast('已停止' + MODE_LABEL[state.captureMode] + '通道采集（F6），在途包仍按序提交'); return true;
    /* v3.12：挂机（Fatbeans 主工具栏）——暂停采集，会话与已捕获包保持，启动 / F5 继续 */
    case 'capture-pause':
      state.capturing = false; CHANNELS[state.captureMode].capturing = false;
      render(); toast('已挂机（暂停采集，会话与已捕获包保持；点「启动 / F5」继续）'); return true;
    case 'capture-restart': restartCapture(); return true;
    /* Web 通道：HTTPS 解密开关（只影响 Web 通道，网卡/应用不受影响） */
    case 'web-toggle':
      if (v !== 'https') return true;
      WEB_CFG.httpsDecrypt = !WEB_CFG.httpsDecrypt;
      render();
      toast(WEB_CFG.httpsDecrypt
        ? '已开启 HTTPS 解密：代理对命中域名做 MITM（需 CA 已信任），明文仅本机显示'
        : '已关闭 HTTPS 解密：只剩 CONNECT 隧道元数据，看不到请求头与正文');
      return true;
    /* v3.10：目标条「隐藏列表 / 显示列表」开关（对应 MainWindow.TogglePicker） */
    case 'toggle-picker':
      state.pickerCollapsed = !state.pickerCollapsed;
      render(); return true;
    /* v3.10：左侧列表「刷新」（原型示意：重绘并回显） */
    case 'picker-refresh':
      render();
      toast('已刷新' + (state.captureMode === 'nic' ? '网卡列表' : '运行中应用列表') + '（原型示意）');
      return true;
    /* v3.10：左侧网卡列表多选（至少保留 1 张；抓包中即热增删采集源，主选 = 最后选中） */
    case 'nic-pick': {
      const id = el.dataset.id;
      if (!NICS.some(n => n.id === id)) return true;
      const picked = selectedNics().map(n => n.id);
      const i = picked.indexOf(id);
      if (i >= 0){
        if (picked.length === 1){ toast('至少保留一张网卡：最后一张不可取消'); return true; }
        picked.splice(i, 1);
      } else picked.push(id);
      state.nicIds = picked;
      state.nicId = picked[picked.length - 1] || 'wlan';
      NIC_CFG.adapter = state.nicId;
      render();
      toast('已' + (i >= 0 ? '移除' : '加入') + '采集网卡「' + nicById(id).name + '」（当前 ' + picked.length + ' 张）');
      return true;
    }
    case 'nic-select':
      state.nicId = el.dataset.id; NIC_CFG.adapter = state.nicId;
      state.nicIds = [state.nicId];
      render();
      toast('已选择网卡「' + curNic().name + '」（重启采集后按新接口抓包）'); return true;
    case 'bpf-preset': {
      const p = BPF_PRESETS.find(x => x[0] === el.dataset.value);
      if (!p) return true;
      NIC_CFG.bpfPreset = p[0]; NIC_CFG.bpf = p[2]; render();
      toast('BPF 已设为「' + p[1] + '」' + (p[2] ? '：' + p[2] : '（空过滤器 = 全部流量）')); return true;
    }
    case 'nic-apply':
      state.dialog = null; render();
      toast('网卡与过滤器已应用（' + curNic().name + ' · ' + (NIC_CFG.bpf || '全部流量') + '）；语法错误会拒绝启动（NIC-2001）'); return true;
    /* v3.2：协议上下文与协议工具（§28.2） */
    case 'proto-focus': state.protoFocus = v; state.protoTool = ''; state.protoToolOut = ''; render(); return true;
    case 'tool-group': state.toolGroup = v; state.protoTool = ''; state.protoToolOut = ''; render(); return true;
    case 'proto-tool': state.protoTool = v; state.protoToolOut = ''; render(); return true;
    case 'proto-tool-run':
      state.protoToolOut = runProtoTool(el.dataset.tool || state.protoTool);
      render(); return true;
    /* 工具输入带入当前包；结果复制走独立 action（tool-copy 复制的是通用工具输出） */
    case 'proto-tool-fill':
      TOOL.input = protoToolSample(el.dataset.tool || state.protoTool) || TOOL.input;
      toast('已带入当前包数据（可编辑后再执行；结果只读）');
      render(); return true;
    case 'proto-tool-copy':
      copyText(state.protoToolOut || '', state.protoToolOut ? '已复制协议工具结果' : '暂无结果可复制'); return true;
    case 'endpoint-kind': state.endpointKind = v; render(); return true;
    case 'expert-level': state.expertLevel = v; render(); return true;
    case 'capture-clear':
      if (readonlySession()){ toast('历史会话只读：不能清空'); return true; }
      PACKETS.length = 0; state.batchSel = []; state.detailId = null; state.detailOpen = false;
      render(); toast('已清空' + MODE_LABEL[state.captureMode] + '通道当前会话的包（其他通道不受影响，序号不回收）'); return true;
    case 'breakpoint':
      state.breakpoint = state.breakpoint === 'off' ? 'http' : state.breakpoint === 'http' ? 'all' : 'off';
      render();
      toast(state.breakpoint === 'off' ? '断点已关闭：规则恢复放行' : '断点已开启（' + (state.breakpoint === 'http' ? '仅 HTTP' : '全部协议') + '）：命中包进入拦截队列');
      return true;
    case 'open-dialog': {
      const d = el.dataset.dialog || 'capture';
      state.dialog = d;
      if (d === 'procs' && !state.procFetched) state.procFetched = clockNow();
      render(); return true;
    }
    case 'dialog-close': state.dialog = null; render(); return true;
    case 'dialog-save':
      toast(state.dialog === 'capture' ? '捕获配置已保存：下次启动生效（协议解析 + 范围）' : '代理配置已保存：立即生效，端口冲突会明确报错');
      state.dialog = null; render(); return true;
    case 'svc-toggle': {
      const k = el.dataset.svc;
      if (!(k in state.services)) return true;
      state.services[k] = !state.services[k];
      render();
      toast((state.services[k] ? '已启动 ' : '已停止 ') + k.toUpperCase() + ' 服务（先排空在途请求 ≤2s；正式实现需二次确认）');
      return true;
    }
    case 'rule-add': addRule(kind); return true;
    case 'rule-del': {
      const list = RULE_DB[kind] || [];
      const i = list.findIndex(r => r.id === id);
      if (i >= 0) list.splice(i, 1);
      render(); toast('规则已删除（写入失败会回滚原状态）'); return true;
    }
    case 'rule-toggle': {
      const r = (RULE_DB[kind] || []).find(x => x.id === id);
      if (r){ r.on = !r.on; render(); toast('规则已' + (r.on ? '启用' : '停用') + '：' + r.name); }
      return true;
    }
    case 'rule-io': toast('已导出 ' + (RULE_DB[kind] || []).length + ' 条规则（JSON · 不含载荷）'); return true;
    case 'rule-io-in': toast('导入前校验版本；不兼容时拒绝并保留原数据（RUL-200x）'); return true;
    case 'queue-pass': case 'queue-drop': {
      const q = INTERCEPT_QUEUE.find(x => x.id === id);
      if (q){ q.done = true; render(); toast('#' + q.seq + ' 已' + (act === 'queue-pass' ? '放行' : '丢弃')); }
      return true;
    }
    case 'sender-proto': SENDER.proto = v; render(); return true;
    case 'sender-loop': SENDER.loop = v; render(); return true;
    case 'sender-add': {
      const cur = PACKETS.find(p => p.seq === state.detailId) || PACKETS[0];
      if (!cur){ toast('请先选择一条包'); return true; }
      SENDER.items.push({ id:Date.now(), label:'#' + cur.seq + ' ' + cur.method + ' ' + cur.url });
      render(); toast('已加入方案：#' + cur.seq);
      return true;
    }
    case 'sender-add-raw':
      SENDER.items.push({ id:Date.now(), label:'明文包 · ' + SENDER.proto.toUpperCase() + ' 0x' + Math.floor(Math.random() * 65535).toString(16).toUpperCase() });
      render(); return true;
    case 'sender-del': SENDER.items = SENDER.items.filter(x => x.id !== id); render(); return true;
    case 'sender-clear': SENDER.items = []; render(); toast('方案已清空（默认方案不可删，仅清空封包）'); return true;
    case 'sender-start': {
      if (!SENDER.items.length){ toast('方案为空：先添加封包'); return true; }
      SENDER.running = true; SENDER.sent = 0; SENDER.failed = 0; render();
      toast('开始发送：' + SENDER.proto.toUpperCase() + ' · ' + (SENDER.loop === 'list' ? '列表循环' : '逐个循环') + ' · 间隔 ' + SENDER.iMin + '–' + SENDER.iMax + 'ms');
      setTimeout(() => {
        if (!SENDER.running) return;
        SENDER.sent++; SENDER.running = false;
        PACKETS.push(newPacket({ proto:SENDER.proto === 'udp' ? 'UDP' : 'TLS 1.3', method:'POST', url:'echo.example.com/send', status:'sent' }));
        render();
        toast('发送完成 1 条：已追加列表尾部（序号递增，标记 ModificationStage）');
      }, 700);
      return true;
    }
    case 'sender-stop': SENDER.running = false; render(); toast('已停止发送（已发出的包不回滚）'); return true;
    case 'http-send': {
      if (!/^https?:\/\//.test(HTTP_SENDER.url)){ toast('URL 非法：必须以 http:// 或 https:// 开头'); return true; }
      HTTP_SENDER.running = true; render();
      setTimeout(() => {
        HTTP_SENDER.running = false; HTTP_SENDER.sent++;
        HTTP_SENDER.resp = HTTP_SENDER.method + ' ' + HTTP_SENDER.url + '\n← 200 OK · 34ms · 128 B\n{"ok":true,"echo":true}';
        PACKETS.push(newPacket({ proto:'TLS 1.3', method:HTTP_SENDER.method, url:HTTP_SENDER.url.replace(/^https?:\/\//, ''), status:'sent' }));
        render(); toast('HTTP 请求已发送：响应摘要可回抓关联');
      }, 700);
      return true;
    }
    case 'http-stop': HTTP_SENDER.running = false; render(); return true;
    case 'http-add': toast('已加入 HTTP 方案（方法 ' + HTTP_SENDER.method + ' · 非幂等不自动重试）'); return true;
    case 'value-eval': {
      const it = VALUES.find(x => x.id === id);
      if (it){ it.result = it.kind === 'expr' ? evalValue(it) : it.result; render(); toast(it.name + ' = ' + it.result); }
      return true;
    }
    case 'value-del': {
      const i = VALUES.findIndex(x => x.id === id);
      if (i >= 0) VALUES.splice(i, 1);
      render(); return true;
    }
    case 'value-add': {
      VALUES.push({ id:Date.now(), name:'新表达式', kind:'expr', src:'{报文长度} / 2', type:'int', result:'—' });
      render(); toast('已添加表达式：仅允许数字与 + - * / 与 {引用}');
      return true;
    }
    case 'value-io': toast('取值方案导入/导出（JSON · 版本校验 · 不含抓包内容）'); return true;
    case 'compare-run': {
      const a = COMPARE.left.trim().split(/\s+/), b = COMPARE.right.trim().split(/\s+/);
      const n = Math.max(a.length, b.length);
      COMPARE.rows = [];
      COMPARE.diff = 0;
      for (let i = 0; i < n; i++){
        const same = a[i] === b[i];
        if (!same) COMPARE.diff++;
        COMPARE.rows.push({ i:i, a:a[i] || '—', b:b[i] || '—', same:same });
      }
      COMPARE.done = true; render();
      toast('比对完成：' + COMPARE.diff + ' 处差异（>' + n + ' 字节时按 64KB 截断）');
      return true;
    }
    case 'compare-hide': COMPARE.hideSame = !COMPARE.hideSame; render(); return true;
    case 'compare-swap': { const t = COMPARE.left; COMPARE.left = COMPARE.right; COMPARE.right = t; render(); return true; }
    case 'tool-tab': TOOL.tab = v; TOOL.findOut = ''; render(); return true;
    case 'tool-run': {
      const s = TOOL.input;
      try {
        const bytes = new TextEncoder().encode(s);
        const b64 = btoa(String.fromCharCode.apply(null, bytes));
        const hex = Array.from(bytes).map(x => x.toString(16).toUpperCase().padStart(2, '0')).join(' ');
        const uni = Array.from(s).map(c => '\\u' + c.charCodeAt(0).toString(16).padStart(4, '0')).join('');
        TOOL.out = 'ASCII    ' + s.replace(/[^\x20-\x7E]/g, '·') + '\n'
          + 'UTF-8    ' + Array.from(bytes).slice(0, 24).join(' ') + (bytes.length > 24 ? ' …' : '') + '\n'
          + 'GB18030  （需平台编码支持，原型略）\n'
          + 'Unicode  ' + uni + '\n'
          + 'URL      ' + encodeURIComponent(s) + '\n'
          + 'Base64   ' + b64 + '\n'
          + 'Hex      ' + (TOOL.upper ? hex.toUpperCase() : hex.toLowerCase()) + '\n'
          + 'MD5/SHA  （由 BCL HashTool 计算，界面只读展示）';
      } catch (err) { TOOL.out = '转换失败：' + err.message; }
      render(); return true;
    }
    case 'tool-copy': copyText(TOOL.out || TOOL.pwd || '', '已复制工具结果（原型示意）'); return true;
    case 'tool-zip': toast('压缩：正式实现经 CompressionTool（GZip/Brotli/Deflate），结果二进制不入日志'); return true;
    case 'tool-unzip': toast('解压超 64MB 中止并提示（防解压炸弹 · TLB-200x）'); return true;
    case 'tool-base64': TOOL.input = btoa(String.fromCharCode.apply(null, new TextEncoder().encode(TOOL.input))); render(); return true;
    case 'tool-base64d': {
      try { TOOL.input = decodeURIComponent(escape(atob(TOOL.input))); render(); }
      catch (err) { toast('Base64 解码失败：输入不是合法 Base64'); }
      return true;
    }
    case 'radix-run': {
      try {
        const s = String(TOOL.radix).trim();
        const bi = /^0x/i.test(s) ? BigInt(s) : /^0b/i.test(s) ? BigInt(s) : BigInt(s);
        TOOL.radixOut = 'DEC  ' + bi.toString(10) + '\nHEX  ' + bi.toString(16).toUpperCase() + '\nOCT  ' + bi.toString(8) + '\nBIN  ' + bi.toString(2);
      } catch (err) { TOOL.radixOut = '转换失败：请输入整数（可带 0x / 0b 前缀）'; }
      render(); return true;
    }
    case 'ts-run': {
      const d = new Date(TOOL.ts.replace(' ', 'T'));
      if (isNaN(d.getTime())){ TOOL.tsOut = '时间格式非法：示例 2026-12-18 21:04:12'; }
      else {
        TOOL.tsOut = 'Unix 秒   ' + Math.floor(d.getTime() / 1000) + '\nUnix 毫秒 ' + d.getTime()
          + '\n本地      ' + d.toLocaleString('zh-CN') + '\nUTC       ' + d.toISOString().replace('T', ' ').slice(0, 19);
      }
      render(); return true;
    }
    case 'regex-run': {
      try {
        const re = new RegExp(TOOL.regex, 'g');
        const ms = TOOL.regexText.match(re) || [];
        TOOL.regexOut = '匹配 ' + ms.length + ' 处' + (ms.length ? '：' + ms.slice(0, 12).join(' | ') : '') + '\n（500ms 超时中止；失败显示原因）';
      } catch (err) { TOOL.regexOut = '正则非法：' + err.message; }
      render(); return true;
    }
    case 'pwd-run': {
      const chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789!@#$%^&*';
      const buf = new Uint32Array(Math.max(4, Math.min(64, Number(TOOL.pwdLen) || 16)));
      crypto.getRandomValues(buf);
      TOOL.pwd = Array.from(buf).map(n => chars[n % chars.length]).join('');
      render(); return true;
    }
    case 'find-run': {
      const src = TOOL.input, kw = TOOL.keyword;
      if (!kw){ TOOL.findOut = '请输入关键词'; render(); return true; }
      const idx = []; let i = src.indexOf(kw);
      while (i >= 0){ idx.push(i); i = src.indexOf(kw, i + kw.length); }
      TOOL.findOut = '命中 ' + idx.length + ' 处' + (idx.length ? '：偏移 ' + idx.slice(0, 10).join(', ') : '') + '\n（只读、分块；不缓存内容）';
      render(); return true;
    }
    case 'extract-run': {
      const src = TOOL.extract, kw = TOOL.keyword;
      const out = []; let i = src.indexOf(kw);
      while (i >= 0 && out.length < 8){
        out.push('…' + src.slice(Math.max(0, i - 12), Math.min(src.length, i + kw.length + 12)) + '…');
        i = src.indexOf(kw, i + kw.length);
      }
      TOOL.findOut = out.length ? out.join('\n') : '未找到“' + kw + '”';
      render(); return true;
    }
    case 'log-level': state.logLevel = v; render(); return true;
    case 'log-clear': state.logCleared = !state.logCleared; render(); toast(state.logCleared ? '仅清空视图，日志文件保留' : '已恢复日志视图'); return true;
    case 'log-export': toast('导出诊断包：日志/配置/计数（不含载荷与 token，需隐私确认）'); return true;
    case 'mcp-copy': copyText('{\n  "mcpServers": { "netlens": { "url": "http://127.0.0.1:' + MCP_CFG.port + '/mcp" } }\n}', '已复制 mcp.json 片段（不含密钥）'); return true;
    case 'api-token': API_CFG.hasToken = true; render(); toast('已生成 token：仅存 ISecretStore，界面只回显“已生成”'); return true;
    case 'webhook-test': toast('测试回调：200 OK · 12ms（原型示意；目标失败按策略放行并记 HOK-200x）'); return true;
    case 'webhook-restore': state.services.webhook = false; render(); toast('已解除 WebHook 接管：拦截/修改/回复/取值规则恢复生效'); return true;
    case 'fwd-test': toast('测试转发：202 Accepted · 8ms（原型示意；目标错误记 FWD-200x）'); return true;
    case 'decoder-pick': DEC_TEST.id = id; DEC_TEST.out = ''; render(); return true;
    case 'decoder-run': {
      const d = DECODERS.find(x => x.id === DEC_TEST.id);
      try {
        if (!d) throw new Error('未选择解码器');
        if (d.id === 2) DEC_TEST.out = DEC_TEST.dir === 'decode' ? decodeURIComponent(escape(atob(DEC_TEST.input))) : btoa(String.fromCharCode.apply(null, new TextEncoder().encode(DEC_TEST.input)));
        else if (d.id === 3) DEC_TEST.out = DEC_TEST.dir === 'decode'
          ? String.fromCharCode.apply(null, DEC_TEST.input.replace(/[^0-9a-fA-F]/g, '').match(/.{2}/g).map(h => parseInt(h, 16)))
          : DEC_TEST.input.split('').map(c => c.charCodeAt(0).toString(16).toUpperCase()).join(' ');
        else if (d.id === 1) DEC_TEST.out = DEC_TEST.input.split('').map(c => String.fromCharCode(c.charCodeAt(0) ^ 0x5A)).join('');
        else DEC_TEST.out = d.name + '：' + (d.id === 5 ? '需要显式提供密钥（B5），原型不执行解密' : '按 wire type 展开需真实载荷（原型略）');
      } catch (err) { DEC_TEST.out = '失败：' + err.message; }
      render(); return true;
    }
    case 'pkt-tab': state.pktTab = v; render(); return true;
    case 'stats-mode': state.statsMode = v; render(); return true;
    case 'stats-period': state.statsPeriod = v; render(); return true;
    case 'stats-dim': state.statsDim = v; render(); return true;
    case 'stats-reset': toast('已重新统计：清空环形历史并重新采样'); return true;
    case 'stats-off': state.statsOn = state.statsOn === false; render(); return true;
    case 'import-file': state.dialog = null; toast('导入：pcap / pcapng / HAR / SAZ / chlsj（按能力与许可证）；不支持时明确提示'); return true;
    case 'upstream-add': UPSTREAM.push({ id:Date.now(), addr:'127.0.0.1:8888', type:'HTTP', on:false }); render(); return true;
    case 'upstream-toggle': { const u = UPSTREAM.find(x => x.id === id); if (u){ u.on = !u.on; render(); } return true; }
    case 'upstream-del': { const i = UPSTREAM.findIndex(x => x.id === id); if (i >= 0) UPSTREAM.splice(i, 1); render(); return true; }
    /* —— v3.3 会话（§30：会话绑定通道，切换会话即切换通道） —— */
    case 'sess-switch': {
      const s = SESSIONS.find(x => x.id === id);
      if (!s) return true;
      if (s.id === state.sessionId) return true;
      loadChannel(s.mode, s.id);
      render();
      toast('已切换到「' + s.name + '」· ' + MODE_LABEL[s.mode] + '通道 · ' + s.packs.length + ' 包'
        + (s.status === 'active' ? '' : '（历史会话只读）'));
      return true;
    }
    case 'sess-new': {
      const now = new Date();
      const hm = String(now.getHours()).padStart(2, '0') + ':' + String(now.getMinutes()).padStart(2, '0');
      const mode = state.captureMode;
      const prev = curSession();
      const s = { id:Date.now(), name:MODE_LABEL[mode] + ' · 会话 ' + hm, started:hm, mode, status:'active', size:0, packs:[] };
      SESSIONS.unshift(s);
      if (prev.status === 'active') prev.status = 'closed';   /* 同通道新会话开启 → 旧会话结束（数据保留，转只读） */
      loadChannel(mode, s.id);           /* 新会话只落在当前通道，其他通道的会话不动 */
      state.capturing = true;
      CHANNELS[mode].capturing = true;
      render();
      toast('已在' + MODE_LABEL[mode] + '通道新建「' + s.name + '」并开始采集；「' + prev.name + '」保留可随时切回');
      return true;
    }
    case 'sess-save': {
      const s = curSession();
      s.size = s.packs.reduce((n, p) => n + p.len, 0);
      if (s.status === 'dirty') s.status = 'closed';
      render();
      toast('会话已保存：' + s.packs.length.toLocaleString('en-US') + ' 包落盘（append-only + Checkpoint）');
      return true;
    }
    case 'sess-export': case 'sess-export-id': {
      const s = act === 'sess-export' ? curSession() : SESSIONS.find(x => x.id === id);
      if (!s) return true;
      toast('导出「' + s.name + '」（' + MODE_LABEL[s.mode] + '通道）：' + String(STORAGE_CFG.fmt).toUpperCase() + '（' + (STORAGE_CFG.includePayload ? '含载荷' : '仅头与元数据') + ' · 64KB 分块 · 不含密钥）');
      return true;
    }
    case 'sess-del': {
      const i = SESSIONS.findIndex(x => x.id === id);
      if (i < 0) return true;
      const s = SESSIONS[i];
      if (s.id === state.sessionId || (CHANNELS[s.mode] && CHANNELS[s.mode].sessionId === s.id)){
        toast('「' + s.name + '」是该通道的当前会话，不能删除：请先切到别的会话');
        return true;
      }
      SESSIONS.splice(i, 1);
      render();
      toast('已删除「' + s.name + '」：仅移除本地库条目，导出文件不受影响');
      return true;
    }
    case 'sess-import':
      toast('导入会话：pcap / pcapng / HAR / SAZ（版本校验失败拒绝并保留原数据 · STO-2003）');
      return true;
    /* —— v3.1 配置中心（§27.3 SettingsService） —— */
    case 'cfg-tab': state.cfgTab = v; render(); return true;
    case 'cfg-save':
      state.cfgDirty = false;
      render();
      toast('配置已保存：捕获/代理下次启动生效，本地服务开关即时生效（CFG-2001）');
      return true;
    case 'cfg-reset':
      Object.assign(CAP_CFG, CFG_DEFAULTS.cap);
      Object.assign(PROXY_CFG, CFG_DEFAULTS.proxy);
      Object.assign(STORAGE_CFG, CFG_DEFAULTS.storage);
      Object.assign(PRIVACY_CFG, CFG_DEFAULTS.privacy);
      Object.assign(APPEAR_CFG, CFG_DEFAULTS.appear);
      state.cfgDirty = true;
      render();
      toast('已恢复默认值：点「保存」后生效');
      return true;
    case 'mobile-panel': state.mobilePanel = v; render(); return true;
    case 'mobile-panel-close': state.mobilePanel = null; render(); return true;
  }
  return false;
}
