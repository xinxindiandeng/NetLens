<!-- 生成文件：node tools/ui-spec.js 自动生成，请勿手改 -->
# 输入字段字典（`data-field` → 原型表单根）

> **层级**：描述层 · 规范（`docs/ui-spec/`）｜**来源**：`docs/ui-prototype/js/**` 里的 `data-field="…"`（含 `cap.<k>` / `services.<k>` 动态展开）
> **统计**：69 个字段。
> **用法**：原型输入框写回通过 `setField`（`js/core/helpers.js`）按 `FIELD_ROOTS`（`js/data/panel-data.js`，`wx` 在 `js/data/wechat.js` 挂载）落到演示对象。
> **禁止**：把这里的字段路径与根对象名当成 C# 配置键 / ViewModel 属性名；真实设置键、默认值与校验见 `src/NetLens.UI/ConfigPage.cs` / `ComposerPanel.cs` 与设置模块（§27.3）。

| 字段路径 | 原型根对象 | 出现位置 |
|---|---|---|
| `api.loopback` | `API_CFG` | `js/panels/panel-renderers.js` |
| `api.port` | `API_CFG` | `js/components/dialogs.js`、`js/panels/panel-renderers.js` |
| `appear.animations` | `APPEAR_CFG` | `js/components/dialogs.js` |
| `appear.density` | `APPEAR_CFG` | `js/components/dialogs.js` |
| `appear.theme` | `APPEAR_CFG` | `js/components/dialogs.js` |
| `appear.zebra` | `APPEAR_CFG` | `js/components/dialogs.js` |
| `cap.defaultMode` | `CAP_CFG` | `js/components/dialogs.js` |
| `cap.forceTcp` | `CAP_CFG` | `js/components/dialogs.js` |
| `cap.scope` | `CAP_CFG` | `js/components/dialogs.js` |
| `captureLimit` | `state` | `js/components/dialogs.js` |
| `compare.left` | `COMPARE` | `js/panels/panel-renderers.js` |
| `compare.right` | `COMPARE` | `js/panels/panel-renderers.js` |
| `decTest.input` | `DEC_TEST` | `js/panels/panel-renderers.js` |
| `edit.payload` | `EDIT_CFG` | `js/panels/panel-renderers.js` |
| `edit.ttl` | `EDIT_CFG` | `js/panels/panel-renderers.js` |
| `edit.win` | `EDIT_CFG` | `js/panels/panel-renderers.js` |
| `fwd.conc` | `FWD_CFG` | `js/panels/panel-renderers.js` |
| `fwd.queue` | `FWD_CFG` | `js/panels/panel-renderers.js` |
| `fwd.target` | `FWD_CFG` | `js/panels/panel-renderers.js` |
| `http.body` | `HTTP_SENDER` | `js/panels/panel-renderers.js` |
| `http.count` | `HTTP_SENDER` | `js/panels/panel-renderers.js` |
| `http.headers` | `HTTP_SENDER` | `js/panels/panel-renderers.js` |
| `http.intervalMs` | `HTTP_SENDER` | `js/panels/panel-renderers.js` |
| `http.method` | `HTTP_SENDER` | `js/panels/panel-renderers.js` |
| `http.url` | `HTTP_SENDER` | `js/panels/panel-renderers.js` |
| `logQuery` | `state` | `js/panels/panel-renderers.js` |
| `mcp.port` | `MCP_CFG` | `js/components/dialogs.js`、`js/panels/panel-renderers.js` |
| `mock.port` | `MOCK_CFG` | `js/panels/panel-renderers.js` |
| `nic.bpf` | `NIC_CFG` | `js/components/dialogs.js`、`js/panels/protocol-panels.js` |
| `nic.buffer` | `NIC_CFG` | `js/components/dialogs.js`、`js/panels/protocol-panels.js` |
| `nic.immediate` | `NIC_CFG` | `js/components/dialogs.js`、`js/panels/protocol-panels.js` |
| `nic.promisc` | `NIC_CFG` | `js/components/dialogs.js`、`js/panels/protocol-panels.js` |
| `nic.snaplen` | `NIC_CFG` | `js/components/dialogs.js`、`js/panels/protocol-panels.js` |
| `privacy.crashReport` | `PRIVACY_CFG` | `js/components/dialogs.js` |
| `privacy.maskHeaders` | `PRIVACY_CFG` | `js/components/dialogs.js` |
| `privacy.redactTokens` | `PRIVACY_CFG` | `js/components/dialogs.js` |
| `privacy.revealWatermark` | `PRIVACY_CFG` | `js/components/dialogs.js` |
| `privacy.telemetry` | `PRIVACY_CFG` | `js/components/dialogs.js` |
| `proxy.bypass` | `PROXY_CFG` | `js/components/dialogs.js` |
| `proxy.http` | `PROXY_CFG` | `js/components/dialogs.js` |
| `proxy.socks5` | `PROXY_CFG` | `js/components/dialogs.js` |
| `proxy.upstream` | `PROXY_CFG` | `js/components/dialogs.js` |
| `proxy.upstreamAddr` | `PROXY_CFG` | `js/components/dialogs.js` |
| `sender.count` | `SENDER` | `js/panels/panel-renderers.js` |
| `sender.iMax` | `SENDER` | `js/panels/panel-renderers.js` |
| `sender.iMin` | `SENDER` | `js/panels/panel-renderers.js` |
| `sender.scheme` | `SENDER` | `js/panels/panel-renderers.js` |
| `storage.autoSave` | `STORAGE_CFG` | `js/components/dialogs.js` |
| `storage.dir` | `STORAGE_CFG` | `js/components/dialogs.js` |
| `storage.fmt` | `STORAGE_CFG` | `js/components/dialogs.js` |
| `storage.includePayload` | `STORAGE_CFG` | `js/components/dialogs.js` |
| `storage.maxSize` | `STORAGE_CFG` | `js/components/dialogs.js` |
| `tool.extract` | `TOOL` | `js/panels/panel-renderers.js` |
| `tool.input` | `TOOL` | `js/panels/panel-renderers.js` |
| `tool.keyword` | `TOOL` | `js/panels/panel-renderers.js` |
| `tool.pwdLen` | `TOOL` | `js/panels/panel-renderers.js` |
| `tool.radix` | `TOOL` | `js/panels/panel-renderers.js` |
| `tool.regex` | `TOOL` | `js/panels/panel-renderers.js` |
| `tool.regexText` | `TOOL` | `js/panels/panel-renderers.js` |
| `tool.ts` | `TOOL` | `js/panels/panel-renderers.js` |
| `tool.upper` | `TOOL` | `js/panels/panel-renderers.js` |
| `webhook.req` | `WEBHOOK_CFG` | `js/panels/panel-renderers.js` |
| `webhook.res` | `WEBHOOK_CFG` | `js/panels/panel-renderers.js` |
| `webhook.url` | `WEBHOOK_CFG` | `js/components/dialogs.js`、`js/panels/panel-renderers.js` |
| `wx.appid` | `WX_FORM` | `js/pages/wechat.js` |
| `wx.profile` | `WX_FORM` | `js/pages/wechat.js` |
| `wx.retCacheMB` | `WX_FORM` | `js/pages/wechat.js` |
| `wx.retDays` | `WX_FORM` | `js/pages/wechat.js` |
| `wx.retMax` | `WX_FORM` | `js/pages/wechat.js` |
