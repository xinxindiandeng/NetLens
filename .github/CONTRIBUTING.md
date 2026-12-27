# 贡献指南

感谢参与 NetLens。提交前请确认下面几点，PR 才能被合并。

## 环境

- .NET SDK 10.0.404+（`global.json` 已锁定，`rollForward: latestPatch`）
- Windows 上做实时抓包验证需要自行安装 Npcap；本项目不打包、不再分发 Npcap

## 本地检查（必须在 PR 前跑通）

```powershell
dotnet build NetLens.sln -c Debug     # Release 下 CS1591（缺 XML 注释）尚未补齐，先以 Debug 为门槛
dotnet test  NetLens.sln -c Debug     # 全绿
```

## 分支流程：只往 `cli` 提，测试通过自动进 `main`

```powershell
git switch cli            # 开发分支，所有提交先落这里
git push origin cli       # 触发 CI（编译 + 全量测试）
```

`cli` 上的 CI 全绿后，`promote` 作业会用 `--ff-only` 把 `cli` 快进合并到 `main` 并推送。
`main` 已有分叉（例如热修复直接进了 `main`）时快进会失败，需要人工合并后再推 `cli`。
不要直接把功能提交推到 `main`，也不要 `git push --force`。

## 代码约定

- 分层：`UI → Application → Services → Modules.* → Kernel`。业务逻辑只写在用例层，视图与 CLI 只做展示与参数解析。
  `NetLens.Architecture.Tests` 会拦截反向引用与越界依赖。
- 对外能力统一通过 `NetLens.Application` 的用例与 DTO 暴露；不要从 UI/CLI 直接调 `NetLens.Services` 以下的类型。
- 用户在界面上看到的文案与错误原因统一中文；代码注释用中文，公开 API 必须有 XML 文档注释。
- 不新增第三方依赖，除非在 `Directory.Packages.props` 中集中管理版本并说明理由（参见 `docs/adr/`）。
- 保持最小改动：能复用既有实现就不要新写抽象，能删就不加。

## 测试

- 非平凡逻辑至少留一个可运行检查：单元测试（首选）或断言式自检。
- 涉及抓包的改动建议附上实机验证说明（网卡、命令、观察到的包数），CI 无法覆盖这部分。

## 提交信息

`<范围>: <一句话说明>`，例如 `capture: 修复短连接尾部包丢失`、`ui: 工具箱改用 Arc 输入框`。

## 文档

- 架构/契约变更需同步更新 `docs/` 下对应文档，并在 `docs/adr/` 新增或修订决策记录。
- `docs/ui-prototype/` 是交互原型，不参与构建；界面能力以 `src/NetLens.UI` 的实现为准。
