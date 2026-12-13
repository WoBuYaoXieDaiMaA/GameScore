# GameScore

一款面向 Windows 的个人游戏评分、评价与榜单管理桌面软件。

可直接前往 [Releases](https://github.com/WoBuYaoXieDaiMaA/GameScore/releases) 下载 **Windows 安装包** 或 **绿色便携包**（已内置 .NET 8 运行环境，开箱即用）。

## 功能介绍

- **多榜单与多视图管理**
  - 支持新建、重命名、置顶、删除榜单以及「全部游戏」跨榜单浏览。
  - 支持列表、封面网格、紧凑三种视图切换，提供深色与浅色主题。
  - 支持多条件搜索、平台筛选、多种排序方式（支持数字分、档位分与文字评价分组排序）以及批量选择模式。
- **游戏记录与富文本长评**
  - 记录游戏名、英文名、游玩版本与年份、游玩平台、首发原版信息、游玩时长、成就进度、评分、短评、长评与封面。
  - 长评支持标题/正文/引用分类、字号、文字颜色、加粗/斜体/下划线，并可放大至整个主界面沉浸编辑。
- **导入与同步**
  - **Excel 导入**：支持 `.xlsx` / `.xlsm` 选择或拖拽导入，自动检测重名并提供冲突处理。
  - **Steam 导入**：支持 Steam Web API 与本机 Steam 扫描（免 Key），可选导入游玩时长与成就进度，支持多语言判重、AI 增量补充判重及单行手动关联。
- **全网检索与可审查批量匹配**
  - 内置 Bangumi 免密钥库与 Steam 商店，可选接入 RAWG、IGDB，支持手动搜索添加及独立匹配信息/封面。
  - 批量匹配支持先预览字段与封面差异，逐条勾选确认后再写入。
- **AI 审查**
  - 支持接入 OpenAI 兼容接口，可选信息审查与封面审查、自定义思考强度，审查完成后勾选应用修正。
- **高清图片分享**
  - 单游戏支持生成「评鉴卡」与完整富文本「长评长图」；榜单支持生成「封面墙」与「排行长图」，支持深浅配色、一键复制与保存 PNG。
- **数据管理与备份**
  - 支持在设置中自定义数据目录并一键迁移数据，支持导出 CSV / JSON 备份与清理重复游戏。

## 环境与构建

### 环境要求

- **操作系统**：Windows 10 / 11（64 位）
- **开发与编译**：[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- **构建安装包（可选）**：[Inno Setup 6](https://jrsoftware.org/isinfo.php)（可通过 `winget install JRSoftware.InnoSetup` 安装）

### 常用命令

```powershell
# 运行单元测试
dotnet test GameScore.sln -c Release

# 编译并运行桌面端
dotnet run --project src\GameScore.App\GameScore.App.csproj

# 发布单文件绿色版 (publish\GameScore\GameScore.exe)
powershell -ExecutionPolicy Bypass -File .\publish.ps1

# 构建自包含 Windows 安装包 (publish\Installer\GameScore_Setup_v1.0.0.exe)
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1 -Version 1.0.0
```
