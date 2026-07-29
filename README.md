# DbStudio — 数据库可视化工具

基于 **Avalonia 12** + **WebView** + **FreeSql** + **LiteDB** 开发的跨平台数据库管理工具，对标 Navicat。

## 技术栈

| 组件 | 版本 | 用途 |
|------|------|------|
| Avalonia | 12.1.0 | 跨平台 UI 框架 |
| Avalonia.Controls.WebView | 12.0.1 | 内嵌 WebView（加载 Monaco SQL 编辑器） |
| FreeSql | 3.5.310 | ORM（连接管理 + 数据查询 + Schema 探查） |
| LiteDB | 5.0.21 | NoSQL 文档数据库原生支持 |
| CommunityToolkit.Mvvm | 8.4.2 | MVVM 模式 |

## 支持的数据库

### 关系型数据库（FreeSql 驱动）

- **MySQL / MariaDB** (FreeSql.Provider.MySql)
- **SQL Server** (FreeSql.Provider.SqlServer)
- **PostgreSQL** (FreeSql.Provider.PostgreSQL)
- **Oracle** (FreeSql.Provider.Oracle)
- **SQLite** (FreeSql.Provider.Sqlite)

### NoSQL 数据库（原生驱动）

- **LiteDB** (LiteDB 5.0.21) — 轻量级 .NET 文档数据库，支持连接字符串模式（`Filename=C:\data.db;Password=1234`）和文件路径模式

## 功能特性

### 连接管理
- 新建 / 编辑 / 删除数据库连接
- 基本模式（填表单）和高级模式（直接连接字符串）
- 连接测试（LiteDB 走独立测试逻辑，不走 FreeSql）
- 连接配置持久化到本地 SQLite（`%AppData%/DbStudio/profiles.db`）
- 文件型数据库（SQLite / LiteDB）提供文件选择对话框

### 数据库浏览
- 左侧树形导航：连接 → 数据库 → 表/视图
- 懒加载展开，双击连接加载数据库列表
- 文件型数据库（SQLite / LiteDB）自动跳过数据库选择层级，直接展示表
- 双击表名进入分页浏览模式
- 双击视图浏览视图数据
- LiteDB 集合自动推断列结构（从首条文档）

### SQL 查询编辑器
- WebView 内嵌 **Monaco Editor**（VS Code 同款编辑器）
- SQL 语法高亮、自动补全
- `Ctrl+Enter` 执行 SQL
- 选中语句后可仅执行选中部分
- 结果集表格展示，支持 NULL 高亮
- 执行消息面板（成功/失败/受影响行数）
- 查询结果超过 1000 行自动截断提示
- CSV 导出
- 简易 SQL 格式化
- 无网络时自动降级为 textarea
- LiteDB 支持原生 SQL 语法查询

### 分页数据浏览
- 表数据分页加载（默认每页 100 行，可切换 50/100/200/500）
- 分页导航：上一页 / 下一页 / 跳转指定页
- 显示总行数和当前页码
- 大数据量不卡顿

### 数据编辑
- **单元格编辑**：点击非主键单元格进入编辑模式
  - 短文本：内嵌 `<input>` 编辑框，Enter 保存 / Esc 取消
  - 长文本（>80 字符或含换行）：弹出大 textarea 模态框，可上下滚动查看
  - 保存/取消按钮浮层，防止误修改
  - NULL 值特殊标记，可编辑为非空
- **删除行**：行尾删除按钮，确认后按主键删除
- **新建表**：
  - 关系型数据库：CREATE TABLE 模板 + 列配置对话框
  - LiteDB：直接创建集合
- **删除表**：工具栏 / 右键菜单删除，确认后执行
- 无主键表自动禁用编辑/删除功能

### 交互设计
- 深色主题（Catppuccin Mocha 配色）
- 标签页管理（多查询并行）
- 状态栏显示操作反馈
- 右键菜单（新建查询 / 刷新 / 编辑 / 删除）
- 可拖拽分割编辑器与结果区域大小

## 架构设计

```
DbStudio/
├── Program.cs              # 入口，启动 AppHost + Avalonia
├── App.axaml(.cs)          # 应用配置
├── AppHost.cs              # 全局服务容器
├── app.manifest            # Windows 10/11 兼容性 + DPI 感知
├── DbStudio.csproj         # 项目依赖
│
├── Models/
│   ├── DbServerType.cs     # 数据库类型枚举 + 扩展方法
│   └── ConnectionProfile.cs# 连接配置实体（FreeSql 持久化）
│
├── Services/
│   ├── DbSessionFactory.cs # FreeSql 实例工厂（按连接+数据库缓存）
│   ├── LiteDbService.cs    # LiteDB 数据访问服务（集合管理/分页/CRUD）
│   ├── ProfileStore.cs     # 连接配置仓储（FreeSql + SQLite）
│   ├── SchemaService.cs    # 数据库 Schema 探查（库列表/表/列）
│   ├── QueryService.cs     # SQL 执行引擎（查询/非查询/分页/编辑）
│   ├── WebServer.cs        # 轻量 HTTP 服务（WebView ↔ 后端通信桥梁）
│   └── EditorAssets.cs     # 嵌入资源加载器
│
├── ViewModels/
│   ├── ViewModelBase.cs
│   ├── MainWindowViewModel.cs  # 主窗口：连接树 + 标签页管理
│   ├── TreeNode.cs             # 树节点（懒加载）
│   ├── ConnectionDialogViewModel.cs # 连接配置对话框
│   └── QueryTabViewModel.cs    # 查询标签页
│
├── Views/
│   ├── MainWindow.axaml(.cs)       # 主窗口 UI
│   ├── ConnectionDialog.axaml(.cs) # 连接配置对话框
│   └── QueryTabView.axaml(.cs)    # WebView 宿主
│
└── Assets/
    └── editor.html            # Monaco 编辑器页面（嵌入资源）
```

### WebView 通信架构

```
┌──────────────────────────────────────────────┐
│            Avalonia UI 主进程                  │
│                                              │
│  ┌──────────┐   ┌────────────────┐           │
│  │ TreeView │   │  NativeWebView │           │
│  │ (左侧树)  │   │  (加载编辑器)   │           │
│  └────┬─────┘   └───────┬────────┘           │
│       │                  │ URL                │
│       │          ┌───────▼────────┐           │
│       │          │  WebServer     │           │
│       │          │  (TcpListener) │           │
│       │          │  127.0.0.1:port│           │
│       │          └───┬──────┬─────┘           │
│       │              │      │                 │
│  ┌────▼────┐  ┌──────▼──┐ ┌▼──────┐ ┌──────┐ │
│  │ Schema  │  │ Query   │ │Profile│ │LiteDb│ │
│  │ Service │  │ Service │ │ Store │ │Service│ │
│  └────┬────┘  └────┬────┘ └───────┘ └──┬───┘ │
│       │            │                    │     │
│  ┌────▼────────────▼──────────┐ ┌──────▼───┐ │
│  │     DbSessionFactory       │ │ LiteDB   │ │
│  │     (FreeSql 实例池)        │ │ Cache    │ │
│  └────────────────────────────┘ └──────────┘ │
└──────────────────────────────────────────────┘
```

**通信流程**：WebView 加载 `http://127.0.0.1:{port}/editor` → Monaco 编辑器通过 `fetch()` 调用内嵌 HTTP 服务的 REST API → WebServer 根据数据库类型路由到 FreeSql 或 LiteDbService → 返回 JSON → 前端渲染结果表格。

### REST API 端点

| 方法 | 路径 | 说明 |
|------|------|------|
| GET | `/editor` | 返回 Monaco 编辑器 HTML |
| GET | `/api/databases?conn={id}` | 获取数据库列表 |
| GET | `/api/tables?conn={id}&db={name}` | 获取表/视图列表 |
| GET | `/api/columns?conn={id}&db={name}&table={name}` | 获取列信息 |
| POST | `/api/execute` | 执行 SQL（body: `{conn, db, sql}`） |
| POST | `/api/query-table` | 分页查询表数据（body: `{conn, db, table, page, pageSize}`） |
| POST | `/api/test` | 测试连接（自动路由 FreeSql / LiteDB） |
| POST | `/api/save-cell` | 单元格编辑保存 |
| POST | `/api/delete-row` | 删除行 |
| POST | `/api/drop-table` | 删除表 |
| POST | `/api/create-table` | 新建表 |

## 运行方式

### 前置条件

- .NET 8.0 SDK 或更高版本
- Windows: 需安装 WebView2 Runtime（Windows 10/11 通常已内置）
- Linux: 需安装 WebKitGTK（`libwebkit2gtk-4.1-dev`）
- macOS: 内置 WKWebView

### 编译运行

```bash
cd DbStudio
dotnet run
```

### 发布

```bash
# Windows 自包含发布
dotnet publish -c Release -r win-x64 --self-contained

# Linux
dotnet publish -c Release -r linux-x64 --self-contained

# macOS
dotnet publish -c Release -r osx-arm64 --self-contained
```

## 使用指南

### 1. 新建连接

点击左上角「＋ 新建连接」，选择数据库类型：

- **关系型数据库**（MySQL / SQL Server / PostgreSQL / Oracle）：填写主机、端口、用户名、密码
- **SQLite**：填写文件路径或点击「浏览…」选择 `.db` 文件
- **LiteDB**：填写连接字符串（如 `Filename=C:\data.db;Password=1234`）或直接浏览选择文件

点击「测试连接」确认后保存。

### 2. 浏览数据

双击左侧连接节点展开 → 双击数据库展开表/视图 → 双击表名进入分页浏览模式。

### 3. SQL 查询

选中连接或数据库后点击「SQL查询」，在编辑器中编写 SQL，按 `Ctrl+Enter` 执行。

### 4. 编辑数据

在表浏览模式下，点击非主键单元格进入编辑：
- 短文本：直接在输入框中修改，Enter 保存 / Esc 取消
- 长文本：弹出大文本框模态窗口，可滚动查看完整内容，修改后点击保存
- 点击行尾 ✕ 按钮删除整行

### 5. 新建 / 删除表

- 点击工具栏「＋ 新建表」，配置列名和类型后创建
- 点击工具栏「✕ 删除表」或右键菜单删除当前表

### 6. 导出结果

查询结果出来后点击「导出CSV」下载。

## 数据存储

- 连接配置：`%AppData%/DbStudio/profiles.db`（SQLite）
- 崩溃日志：`%AppData%/DbStudio/crash.log`
