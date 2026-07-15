# Jellyfin Collection Collage

这是一个 Jellyfin 插件，用于给自动或手动创建的合集（`BoxSet`）生成拼接封面。它会读取合集内影片已有的本地主封面，调用 Jellyfin 自带的 `IImageProcessor.CreateImageCollage` 生成一张新的 `Primary` 图片。

## 行为

- 只使用 Jellyfin 已经识别到的本地 `Primary` 图片，不进行网络刮削。
- 默认要求至少 2 张影片封面才生成合集封面。
- 默认不覆盖已有合集封面；可在插件配置页开启替换。
- 插件作为 `ICustomMetadataProvider<BoxSet>` 参与合集刷新；当合集创建或刷新时自动运行。
- 开启“替换已有合集封面”后，插件会记录生成输入的指纹；合集新增影片、影片海报变化或拼图尺寸变化时，下次合集刷新会自动重做封面。

## 构建

```bash
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_ROOT="$HOME/.dotnet"
dotnet publish Jellyfin.Plugin.CollectionCollage/Jellyfin.Plugin.CollectionCollage.csproj -c Release -o publish
```

当前项目默认按 Jellyfin `10.9.x` ABI、`net8.0` 编写。如果你的 Jellyfin 是更高版本，建议把 `Jellyfin.Plugin.CollectionCollage.csproj` 中的 `Jellyfin.Controller` 和 `Jellyfin.Model` 版本改成与你的 Jellyfin 服务端版本一致，并同步调整 `build.yaml` 与 `meta.json` 的 `targetAbi`。

## 安装

Linux 原生安装的常见路径是 `/var/lib/jellyfin/plugins`：

```bash
cd /home/hatsuka/workspace/mediahub/jellyfin-plugin-collection-collage
dotnet publish Jellyfin.Plugin.CollectionCollage/Jellyfin.Plugin.CollectionCollage.csproj -c Release -o publish

sudo mkdir -p "/var/lib/jellyfin/plugins/Collection Collage"
sudo cp publish/Jellyfin.Plugin.CollectionCollage.dll meta.json "/var/lib/jellyfin/plugins/Collection Collage/"
sudo chown -R jellyfin:jellyfin "/var/lib/jellyfin/plugins/Collection Collage"
sudo systemctl restart jellyfin
```

Docker 安装时，把 `publish/Jellyfin.Plugin.CollectionCollage.dll` 和 `meta.json` 放到容器配置目录的 `plugins/Collection Collage/` 下。常见路径是宿主机映射出来的 `/path/to/config/plugins/Collection Collage/`，容器内通常对应 `/config/plugins/Collection Collage/`。

重启 Jellyfin 后，到 Dashboard -> Plugins -> My Plugins 确认 `Collection Collage` 已加载，再进入插件配置页确认启用。

## 通过 Jellyfin 插件仓库安装

这个项目带有 GitHub Actions 发布流程。推送 `v*` 标签后，GitHub 会自动构建插件、发布 zip，并在 `manifest` release 中生成 Jellyfin 可添加的仓库清单。

第一次上传到 GitHub：

```bash
cd /home/hatsuka/workspace/mediahub/jellyfin-plugin-collection-collage
git init
git add .
git commit -m "Initial Collection Collage plugin"
git branch -M main
git remote add origin https://github.com/<OWNER>/jellyfin-plugin-collection-collage.git
git push -u origin main
```

发布第一个版本：

```bash
git tag -a v1.0.0 -m "Initial release"
git push origin v1.0.0
```

GitHub Actions 完成后，在 Jellyfin 控制台添加插件仓库：

```text
Repository name: Collection Collage
Repository URL:  https://github.com/<OWNER>/jellyfin-plugin-collection-collage/releases/download/manifest/manifest.json
```

如果访问 GitHub 较慢，也可以添加自动生成的国内加速清单：

```text
https://github.com/<OWNER>/jellyfin-plugin-collection-collage/releases/download/manifest/manifest_cn.json
```

然后进入 Dashboard -> Plugins -> Catalog，找到 `Collection Collage` 安装，安装后重启 Jellyfin。

## 触发方式

自动合集创建后，Jellyfin 的 `CollectionManager` 会给新合集排队刷新；插件会在这个刷新里生成封面。如果已有合集之前没有封面，也可以运行“扫描媒体库”或手动刷新合集触发生成。

默认不覆盖已有合集封面。如果要重做已有封面，可以先在插件配置页开启“替换已有合集封面”，再刷新目标合集；或者删除该合集已有封面后刷新。

两张影片海报生成重复的四宫格是 Jellyfin 内置拼图器的补位行为。后续影片加入合集后，需要让 Jellyfin 再次刷新该合集；开启“替换已有合集封面”时，插件会检测参与拼图的海报集合是否变化并覆盖旧图。插件从旧版本升级后，已有合集会在首次刷新时重做一次，以建立输入指纹。
