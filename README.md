![Melvor2Aurora · Unlimited Offline / 无限离线](media/cover.png)

# Melvor2Aurora-UnlimitedOffline

**04 / Unlimited Offline · 无限离线 · v0.1.0**

[English](#english) · [简体中文](#简体中文) · [Screenshots / 游戏截图](#screenshots--游戏截图) · [Downloads / 下载](https://github.com/transbot/Melvor2Aurora-UnlimitedOffline/releases/latest) · [Source / 源码](https://github.com/transbot/Melvor2Aurora-UnlimitedOffline) · [Issues / 反馈](https://github.com/transbot/Melvor2Aurora-UnlimitedOffline/issues)

## English

Come back after a long break and let the game finish its usual offline work. **No time limit** is on by default. After loading a character, press **F6** to change it. Press **F6** again or **Esc** to close.

- Choose **7, 30 or 90 days** to limit a long catch-up, or **Use the game’s limit** to leave the next load to the game. A higher limit already earned in the game is preserved. Your choice applies to future loads across characters on this device.
- The game still checks supplies, deaths and stop conditions. An activity that ends stays stopped. The mod does not increase production speed or generate extra time.
- Long absences are processed in batches. The game’s meter tracks the current batch. The bottom line shows total progress and an estimate of the time left. Catch-up can take several minutes. You may see several native summaries.
- Each batch ends with a **local save**. If the game closes unexpectedly, reopen the same local character on this device. The mod resumes from the last confirmed save. Time since that save is counted separately. If the save and checkpoint disagree, catch-up pauses. Back up both files before investigating. Switching computers or restoring a cloud copy cannot transfer an unfinished job.

### Windows installation

Works on its own. Other Aurora mods and the Mod API are optional.

1. Back up your saves and exit the game. Extract the entire [`Melvor2Aurora-UnlimitedOffline-0.1.0-win64.zip`](https://github.com/transbot/Melvor2Aurora-UnlimitedOffline/releases/download/v0.1.0/Melvor2Aurora-UnlimitedOffline-0.1.0-win64.zip) into a separate folder outside the game. Keep the folder for removal.
2. Double-click **install.cmd**. It searches your Steam libraries automatically. If there is one match, check the path and press Enter. For multiple matches, enter the number of the edition you play. If needed, select **M** at the selection prompt and enter the folder containing **Melvor2.exe**.
3. Launch normally. No separate loader download is needed. If another loader owns game startup, use its uninstaller first.

**Removal** · Finish any pending catch-up, exit the game and run **uninstall.cmd** from the extracted folder. Select the same installation. This leaves other Aurora modules, saves and settings in place. It cannot undo progress already saved.

The settings file is `user://mods/aurora_offline/settings.json`. Checkpoint records in this folder are per character. The panel follows the game’s active language and has 13 translations. Tested in an isolated Windows build of **0.11.9-alpha.7** with local saves. Cloud recovery and other platforms have not been verified.

### Screenshots · 游戏截图

[F6 settings on a test character](https://github.com/transbot/Melvor2Aurora-UnlimitedOffline/tree/main/media/screenshots). Select an image for the full-size view.

| English | 简体中文 |
| :---: | :---: |
| [![Unlimited Offline · English](media/screenshots/en_GB.png)](media/screenshots/en_GB.png) | [![Unlimited Offline · 简体中文](media/screenshots/zh_CN.png)](media/screenshots/zh_CN.png) |

| 日本語 | 한국어 |
| :---: | :---: |
| [![Unlimited Offline · 日本語](media/screenshots/ja_JP.png)](media/screenshots/ja_JP.png) | [![Unlimited Offline · 한국어](media/screenshots/ko_KR.png)](media/screenshots/ko_KR.png) |

<details>
<summary>More languages · Deutsch, Français, 繁體中文, Português (Brasil)</summary>

| Deutsch | Français |
| :---: | :---: |
| [![Unlimited Offline · Deutsch](media/screenshots/de_DE.png)](media/screenshots/de_DE.png) | [![Unlimited Offline · Français](media/screenshots/fr_FR.png)](media/screenshots/fr_FR.png) |

| 繁體中文 | Português (Brasil) |
| :---: | :---: |
| [![Unlimited Offline · 繁體中文](media/screenshots/zh_TW.png)](media/screenshots/zh_TW.png) | [![Unlimited Offline · Português (Brasil)](media/screenshots/pt_BR.png)](media/screenshots/pt_BR.png) |

</details>

## 简体中文

离开游戏多天后，载入角色就会自动结算离线进度。默认**不限时长**。进入角色后按 **F6** 打开设置，再按一次 **F6** 或 **Esc** 关闭。

- 可以把上限设为 **7 天、30 天、90 天**，也可以选**沿用游戏设置**。游戏内已有的更高上限会保留。设置在下次读档时生效，本机各角色共用。
- 离线期间仍按游戏规则消耗材料、判断死亡和停止条件。活动结束后不会自动重启。插件不提高生产速度，也不赠送时间。
- 长时间离线会分段结算。游戏原有的进度条显示当前这一段，屏幕底部显示总进度和预计剩余时间。离开时间越久，结算越慢，可能需要几分钟，也可能看到多份游戏原有的结算摘要。
- 每段结束都会**保存到本机**。意外退出后，在同一台电脑上载入同一份本地存档，即可从上次确认的位置继续。新离开的时间另计。存档和进度记录不一致时会暂停补算，请先备份两者。切换设备或只恢复云存档，无法带走未完成的进度。

### Windows 安装

可独立安装，无需另装 Mod API 或其他 Aurora 插件。

1. 备份存档，完全退出游戏。将 [`Melvor2Aurora-UnlimitedOffline-0.1.0-win64.zip`](https://github.com/transbot/Melvor2Aurora-UnlimitedOffline/releases/download/v0.1.0/Melvor2Aurora-UnlimitedOffline-0.1.0-win64.zip) 完整解压到游戏目录外的独立文件夹，保留文件夹以便卸载。
2. 双击 **install.cmd**。安装程序会在 Steam 库内**自动查找**游戏目录。只找到一个时核对路径后按回车。找到多个时输入常用版本的编号。必要时按 **M** 手动指定包含 **Melvor2.exe** 的目录。
3. 照常启动游戏，无需另行下载加载器。如有其他加载器占用启动入口，请先用它原来的工具卸载。

**卸载**时，先等离线结算完成，退出游戏，再双击解压目录里的 **uninstall.cmd**，选中同一目录。卸载会保留其他 Aurora 模块、存档和设置。已保存的进度不会回退。

设置文件位于 `user://mods/aurora_offline/settings.json`，同目录下按角色分别保存进度记录。设置页跟随游戏当前语言，内置 13 种译文。测试环境为 **0.11.9-alpha.7** 的 Windows 隔离构建和本地存档，尚未验证跨设备云存档恢复及其他平台。

### Build and test · 构建与测试

.NET 10 SDK · Python 3.12 · Windows PowerShell 5.1+

```powershell
python -B -X utf8 tests/check.py
python -B -X utf8 -m unittest discover -s tests -v
dotnet run --project tests/Logic.csproj -c Release
.\build.ps1 -ManagedDir "<game folder>\data_GamesByMalcs.Melvor2_windows_x86_64"
```

Build with your own installation. The package does not contain game libraries.

请使用自己的游戏安装目录编译。安装包不包含游戏程序集。

[MIT](LICENSE) · Unofficial community mod · 非官方社区模组
