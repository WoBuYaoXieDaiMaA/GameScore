# GameScore

一款面向 Windows 桌面的个人游戏评价、评分与榜单管理软件（基于 **.NET 8 + WPF + SQLite**），采用暗色极简 UI 设计，支持本地离线持久化、多榜单管理、全网游戏库检索匹配以及 OpenAI 兼容接口的 AI 信息/封面审查。

## 核心功能

- **多榜单与极简侧边栏**：支持新建、重命名、置顶（图钉标识与置顶分隔线）、删除榜单以及「全部游戏」跨榜单视图。
- **完整游戏资料与评价**：记录中文名、官方英文名、游玩版本正式英文名、游玩年份、主流多选游玩平台、最早发售原版（原版名 / 首发多平台 / 最早年份）、评分（支持数字分、如 `9?` 档位分与文字评价自动分组排序）、短评、长评与封面。
- **三种浏览视图**：列表视图、封面网格视图与紧凑视图，图片异步后台解码缓存，启动与滚动流畅不卡顿。
- **Excel 导入与多格式导出**：支持导入 `.xlsx` / `.xlsm`（含重复冲突检测与批量策略选择）、一键清理重复条目，以及导出 CSV / JSON 备份。
- **全网游戏库搜索与版本/封面独立匹配**：
  - 默认内置免密钥 **Bangumi** 全平台中文游戏库（自动追溯原版发售信息）与 **Steam** 官方 PC 无主机框竖版封面（`library_600x900.jpg`），并可选接入 **RAWG** / **IGDB**。
  - 详情页支持**「匹配信息」**与**「匹配封面」**独立操作（含本地封面导入），互不覆盖。
- **AI 信息审查与封面审查**：
  - 支持任意 OpenAI 兼容接口（DeepSeek / OpenAI / Gemini / 通义千问 / 硅基流动 / 本地 Ollama 等）。
  - 可自由勾选「信息审查」或「封面审查」、自定义思考强度（关闭 / 低 / 高 / 最高），实时展示 Token 消耗与缓存命中，支持中途断连保留已完成结果及连接超时检测。

## 项目结构

```text
GameScore.sln
├── src/
│   ├── GameScore.Core/            # 领域模型、接口、排序/解析/冲突服务
│   ├── GameScore.Infrastructure/  # SQLite 仓储、Excel 导入导出、Bangumi/Steam/RAWG/IGDB 数据源、AI 审查服务
│   └── GameScore.App/             # WPF 暗色极简桌面端 UI 与 ViewModel
├── tests/
│   └── GameScore.Tests/           # xUnit 单元测试
└── publish.ps1                    # 一键测试并打包单文件 Windows x64 exe
```

## 构建与打包

环境要求：Windows + [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
# 运行全部单元测试
dotnet test GameScore.sln -c Release

# 一键测试并发布单文件可执行程序至 publish/GameScore/GameScore.exe
powershell -ExecutionPolicy Bypass -File .\publish.ps1
```

软件默认以**绿色便携模式**将数据库与配置保存在 `GameScore.exe` 同级的 `Data/` 目录中（`gamescore.db`、`settings.json`、`covers/`）。
