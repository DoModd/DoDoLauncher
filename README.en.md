<div align="center">

<sub><a href="README.md">Tiếng Việt</a> · <b>English</b></sub>

<br><br>

<picture><source media="(prefers-color-scheme: dark)" srcset="assets/logo-dark.svg"><img alt="DoDo Launcher" src="assets/logo-light.svg" width="96" height="96"></picture>

# **DoDo** `launcher`

An all-in-one launcher for **Silver Palace** (PC): mods, Vietnamese translation, graphics and addons in a single window.

<a href="https://github.com/DoModd/DoDoLauncher/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/DoModd/DoDoLauncher?style=flat-square&label=release&labelColor=0f0f0f&color=18181b"></a>
<img alt="Windows 10/11 x64" src="https://img.shields.io/badge/platform-Windows_10%2F11_x64-18181b?style=flat-square&labelColor=0f0f0f">
<img alt="Interface: Vietnamese / English" src="https://img.shields.io/badge/interface-Vietnamese%2FEnglish-18181b?style=flat-square&labelColor=0f0f0f">
<img alt=".NET Self-Contained" src="https://img.shields.io/badge/.NET-Self--Contained-18181b?style=flat-square&labelColor=0f0f0f">

<br>

<a href="https://github.com/DoModd/DoDoLauncher/releases/latest/download/DoDoLauncher-Setup-x64.exe"><picture><source media="(prefers-color-scheme: dark)" srcset="https://img.shields.io/badge/Download_Installer-Setup_x64-ffffff?style=for-the-badge&labelColor=ffffff"><img alt="Download the installer (Setup x64)" src="https://img.shields.io/badge/Download_Installer-Setup_x64-09090b?style=for-the-badge&labelColor=09090b"></picture></a>
&nbsp;
<a href="https://github.com/DoModd/DoDoLauncher/releases/latest/download/DoDoLauncher-Portable-x64.zip"><img alt="Download the portable build (.zip)" src="https://img.shields.io/badge/Download_Portable-.zip-3f3f46?style=for-the-badge&labelColor=27272a"></a></a>

<sub><a href="https://github.com/DoModd/DoDoLauncher/releases">All releases</a></sub>

<br><br>

<img alt="Mod library in DoDo Launcher" src="assets/preview.png" width="100%">

</div>

> [!IMPORTANT]
> The launcher interface comes in **Vietnamese and English** — chosen on first launch (auto-detected from your Windows display language) and switchable anytime in Settings. Where this page names a button or menu, the Vietnamese label is shown in bold with its meaning in brackets.

## Features

| Hot reload while playing | Built-in GameBanana | DLSS5 and ReShade | Vietnamese translation | Self-updating |
|:---:|:---:|:---:|:---:|:---:|
| Toggle mods without quitting the game | Browse and install mods in the launcher | Neural Rendering, Frame Gen, filters | The translation app and text in one window | Update notice, taskbar flash |

<table>
<tr>
<td width="50%" valign="top">
<h3>Mod management</h3>
<ul>
<li>Import, enable/disable, rename, group, assign to a character, add notes</li>
<li>Multi-select, save <b>presets</b>, <b>one mod per character</b> mode</li>
<li>Warnings for <b>duplicate mods, mods that overwrite each other, and broken files</b></li>
<li>Enable/disable mods <b>while the game is running</b>, then use the loader's hot reload</li>
<li>Rebind keys for in-game panels (<code>Snow</code>, <code>Camera+</code>, <code>HUD</code>, <code>FreeCam</code>)</li>
</ul>
</td>
<td width="50%" valign="top">
<h3>GameBanana, built in</h3>
<ul>
<li>Browse, search and install mods <b>without leaving the launcher</b></li>
<li>Checks installed mods for newer versions</li>
<li>Large files download faster from <b>several servers at once</b>, verified with <b>MD5</b></li>
</ul>
</td>
</tr>
<tr>
<td width="50%" valign="top">
<h3>Graphics and effects</h3>
<ul>
<li><b>DLSS5 (Neural Rendering)</b>, <b>Frame Gen</b> and ready-made presets</li>
<li><b>ReShade</b> filter library with <b>previews and side-by-side comparison</b></li>
</ul>
</td>
<td width="50%" valign="top">
<h3>Vietnamese translation, built in</h3>
<ul>
<li>Runs the full <b>SilverPalaceTools Việt Hóa</b> app inside the launcher</li>
<li>Updates the app and the translation before it opens</li>
<li>Tells you when the game is holding the files, with a quick <b>close game</b> button</li>
</ul>
</td>
</tr>
<tr>
<td width="50%" valign="top">
<h3>Addons and extras</h3>
<ul>
<li>Addon Manager, <code>.asi</code> modules, <b>UE4SS</b> Lua mods, <b>FreeCam</b></li>
<li>Screenshot viewer, download manager (<b>pause / resume</b>)</li>
<li>Quick start with a loading screen, and tabs that switch without lag</li>
</ul>
</td>
<td width="50%" valign="top">
<h3>Smart updates</h3>
<ul>
<li>Checks for a new version periodically</li>
<li>Shows an update button and <b>flashes the taskbar</b> when one is available</li>
</ul>
</td>
</tr>
</table>

## Download

| Build | File | For |
|---|---|---|
| **Installer** (recommended) | [`DoDoLauncher-Setup-x64.exe`](https://github.com/DoModd/DoDoLauncher/releases/latest/download/DoDoLauncher-Setup-x64.exe) | Most people |
| **Portable** | [`DoDoLauncher-Portable-x64.zip`](https://github.com/DoModd/DoDoLauncher/releases/latest/download/DoDoLauncher-Portable-x64.zip) | Extract, then run. **Do not** run it from inside the zip |

[All releases](https://github.com/DoModd/DoDoLauncher/releases)

**System requirements**

- Windows 10 or 11 (64-bit)
- Silver Palace for PC installed
- No separate .NET install needed for the launcher
- The launcher runs with administrator rights

## Quick start

1. Download the **installer** and run it.
2. Open the launcher, go to **Cài đặt** (Settings) and pick the game folder (the one containing `SilverPalaceClient.exe`).
3. Drag mods in or press **Import**, switch on the mods you want, then press **Chơi** (Play).

> [!NOTE]
> The files are not code-signed, so SmartScreen may warn you: choose **More info**, then **Run anyway**.

## Your data

```text
DoDoLauncher\
├── DoDoLauncher.exe
├── Data\              settings, downloaded resources
└── Mods\              your mods
```

> [!WARNING]
> The mod folders inside the game are only links (symlinks) pointing to `Mods\`. **Do not delete the launcher folder before moving your mods back** (**Cài đặt → Thư mục mod**, that is Settings → Mod folder).

> [!CAUTION]
> Using mods and tools that modify the game can get an account banned. You use them at your own risk.

## Troubleshooting

<details>
<summary><b>Common problems</b></summary>

<br>

| Problem | What to do |
|---|---|
| `The specified data could not be decrypted` while downloading | Turn on [Cloudflare WARP](https://one.one.one.one/), switch networks, use a cable, or update your network adapter driver |
| The translation cannot be updated or removed | Quit the game first |
| The Vietnamese translation tab is blank | Press **Khởi động lại app Việt hóa** (Restart the translation app) |
| Mods do not load | Change **Loader mod** in **Cài đặt** (Settings), or press **Gỡ loader** (Remove loader) and then **Chơi** (Play) again |
| The translation reports a version mismatch | The game is newer than the translation. Wait for the translators to update it |

</details>

## Sources and credits

DoDo Launcher is a community project. It is **not affiliated with or endorsed by** the publisher of Silver Palace or the groups below. Each component belongs to its authors.

<details>
<summary><b>List of sources</b></summary>

<br>

| Source | Used for |
|---|---|
| [SilverPalaceTools](https://silverpalacetools.com/) | The Vietnamese translation app and text |
| [Aurora](https://getaurora.moe/) ([docs](https://docs.getaurora.moe/)) | Mod loader and addon list; feature reference |
| [SilverPalaceToolbox](https://dl.modulus.top/releases/silverpalace-toolbox/) | Graphics resource packs; feature reference |
| ARG Mod Manager | Interface and mod-management reference |
| [GameBanana](https://gamebanana.com/) | Mods and mod information |
| [ReShade](https://reshade.me/) | Image filters |
| [7-Zip](https://www.7-zip.org/) | Archive extraction |
| [Inter](https://rsms.me/inter/) (SIL OFL) | Typeface |

</details>

If an author wants the credit changed or content removed, please open an [issue](https://github.com/DoModd/DoDoLauncher/issues).

---

<div align="center">
<sub><a href="https://github.com/DoModd/DoDoLauncher/releases">Releases</a> · <a href="CHANGELOG.md">Changelog</a> · <a href="CONTRIBUTING.md">Contributing</a> (Tiếng Việt) · <a href="LICENSE">LICENSE</a> · <a href="src">Source</a> · <a href="https://github.com/DoModd/DoDoLauncher/issues/new/choose">New issue</a></sub>
</div>
