#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

[Setup]
AppId={{B5F4C81A-7C9E-4D13-9A2B-6F4D81C3E901}
AppName=GameScore
AppVersion={#MyAppVersion}
AppVerName=GameScore {#MyAppVersion}
AppPublisher=GameScore
AppPublisherURL=https://github.com/WoBuYaoXieDaiMaA/GameScore
AppSupportURL=https://github.com/WoBuYaoXieDaiMaA/GameScore
DefaultDirName={autopf}\GameScore
DefaultGroupName=GameScore
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\publish\Installer
OutputBaseFilename=GameScore_Setup_v{#MyAppVersion}
SetupIconFile=..\src\GameScore.App\Assets\AppIcon.ico
UninstallDisplayIcon={app}\GameScore.exe
UninstallDisplayName=GameScore
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupWindowTitle=安装 — %1
UninstallAppTitle=卸载 %1
UninstallAppFullTitle=卸载 %1
ButtonBack=< 上一步(&B)
ButtonNext=下一步(&N) >
ButtonInstall=安装(&I)
ButtonFinish=完成(&F)
ButtonCancel=取消
ButtonBrowse=浏览(&R)...
ButtonYes=是(&Y)
ButtonNo=否(&N)
ButtonOK=确定
WelcomeLabel1=欢迎使用 [name] 安装向导
WelcomeLabel2=即将安装 [name/ver] 到你的电脑。%n%nGameScore 是一款个人游戏评分、评价与榜单管理软件（已内置全部运行环境，无需额外安装 .NET）。%n%n点击「下一步」继续安装。
WizardSelectDir=选择安装位置
SelectDirDesc=你想将 [name] 安装到哪里？
SelectDirLabel3=安装程序将把 [name] 安装到以下文件夹中。
SelectDirBrowseLabel=点击「下一步」继续，如需更换安装路径请点击「浏览」。
DiskSpaceMBLabel=至少需要 [mb] MB 可用磁盘空间。
WizardSelectTasks=选择附加任务
SelectTasksDesc=你希望安装程序执行哪些附加任务？
SelectTasksLabel2=请选择安装 [name] 时要执行的附加任务，然后点击「下一步」：
WizardReady=准备安装
ReadyLabel1=安装程序已准备好在你的电脑上安装 [name]。
ReadyLabel2a=点击「安装」开始安装，或点击「上一步」查看或修改设置。
WizardInstalling=正在安装
InstallingLabel=正在安装 [name]，请稍候...
FinishedHeadingLabel=[name] 安装完成
FinishedLabelNoIcons=安装程序已在你的电脑上完成 [name] 的安装。
FinishedLabel=安装程序已在你的电脑上完成 [name] 的安装。用户数据将独立保存在 LocalAppData\GameScore 中，后续升级不会丢失数据。
ClickFinish=点击「完成」退出安装向导。
RunEntryShellExec=运行 %1
ExitSetupTitle=退出安装
ExitSetupMessage=安装尚未完成。如果现在退出，程序将不会被安装。%n%n你确定要退出安装吗？
ConfirmUninstall=确定要彻底卸载 %1 及其所有组件吗？（你的评分数据库和封面数据会保留在 LocalAppData\GameScore 中）

[CustomMessages]
CreateDesktopIcon=创建桌面快捷方式
AdditionalIcons=快捷方式：
LaunchProgram=安装完成后立即启动 %1

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\publish\InstallerStage\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\GameScore"; Filename: "{app}\GameScore.exe"
Name: "{autodesktop}\GameScore"; Filename: "{app}\GameScore.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\GameScore.exe"; Description: "{cm:LaunchProgram,GameScore}"; Flags: nowait postinstall skipifsilent
