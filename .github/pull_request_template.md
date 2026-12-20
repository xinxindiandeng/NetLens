<!-- 标题建议：<范围>: <一句话说明> -->

## 变更内容


## 关联 issue


## 检查项

- [ ] `dotnet build NetLens.sln -c Release` 零警告通过
- [ ] `dotnet test NetLens.sln -c Release` 全绿
- [ ] 未引入新的第三方依赖（若引入，已在 `Directory.Packages.props` 集中管理并说明理由）
- [ ] 业务逻辑只写在用例层，视图/CLI 无业务规则
- [ ] 新增/变更行为有对应测试（或说明无法自动化的原因）
- [ ] 相关 `docs/` 文档与 `docs/adr/` 决策记录已同步

## 实机验证（涉及抓包/网络时填写）

- 网卡 / 命令 / 关键参数：
- 观察结果（包数、会话、导出文件）：
