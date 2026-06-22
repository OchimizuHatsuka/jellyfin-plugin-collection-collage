#!/usr/bin/env python3
import argparse
import hashlib
import json
import os
from datetime import datetime, timezone
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.request import urlopen


PLUGIN_GUID = "62eae5ef-5266-423c-911e-cb3f18a1f121"
PLUGIN_NAME = "Collection Collage"
PLUGIN_DESCRIPTION = (
    "Generates a primary image for Jellyfin box sets by composing local primary "
    "images from collection items."
)
PLUGIN_OVERVIEW = "Generate poster collages for Jellyfin collections."
PLUGIN_CATEGORY = "Metadata"


def normalize_version(tag: str) -> str:
    version = tag.removeprefix("v")
    parts = version.split(".")
    if len(parts) > 4:
        raise ValueError(f"Version tag has too many parts: {tag}")
    if not all(part.isdigit() for part in parts):
        raise ValueError(f"Version tag must contain only numeric parts: {tag}")
    parts.extend("0" for _ in range(4 - len(parts)))
    return ".".join(parts)


def md5sum(path: Path) -> str:
    digest = hashlib.md5()
    with path.open("rb") as file:
        for chunk in iter(lambda: file.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def read_changelog(path: str | None) -> str:
    if not path:
        return "Initial release."

    content = Path(path).read_text(encoding="utf-8").strip()
    return content or "Initial release."


def base_manifest(owner: str) -> list[dict]:
    return [
        {
            "guid": PLUGIN_GUID,
            "name": PLUGIN_NAME,
            "description": PLUGIN_DESCRIPTION,
            "overview": PLUGIN_OVERVIEW,
            "owner": owner,
            "category": PLUGIN_CATEGORY,
            "versions": [],
        }
    ]


def load_existing_manifest(repo: str, owner: str) -> list[dict]:
    url = f"https://github.com/{repo}/releases/download/manifest/manifest.json"
    try:
        with urlopen(url, timeout=20) as response:
            return json.load(response)
    except HTTPError as error:
        if error.code == 404:
            return base_manifest(owner)
        raise
    except URLError:
        return base_manifest(owner)


def build_version_entry(
    artifact: Path,
    repo: str,
    tag: str,
    target_abi: str,
    changelog: str,
) -> dict:
    return {
        "version": normalize_version(tag),
        "changelog": changelog,
        "targetAbi": target_abi,
        "sourceUrl": f"https://github.com/{repo}/releases/download/{tag}/{artifact.name}",
        "checksum": md5sum(artifact),
        "timestamp": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S"),
    }


def update_manifest(manifest: list[dict], owner: str, version_entry: dict) -> list[dict]:
    plugin = next((item for item in manifest if item.get("guid") == PLUGIN_GUID), None)
    if plugin is None:
        plugin = base_manifest(owner)[0]
        manifest.insert(0, plugin)

    plugin.update(
        {
            "name": PLUGIN_NAME,
            "description": PLUGIN_DESCRIPTION,
            "overview": PLUGIN_OVERVIEW,
            "owner": owner,
            "category": PLUGIN_CATEGORY,
        }
    )
    versions = [
        item
        for item in plugin.get("versions", [])
        if item.get("version") != version_entry["version"]
    ]
    plugin["versions"] = [version_entry, *versions]
    return manifest


def write_json(path: Path, data: list[dict]) -> None:
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def write_cn_manifest(path: Path, data: list[dict], cn_domain: str) -> None:
    cn_domain = cn_domain.rstrip("/")
    content = json.dumps(data, ensure_ascii=False, indent=2)
    content = content.replace("https://github.com", f"{cn_domain}/https://github.com")
    path.write_text(content + "\n", encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser(description="Generate a Jellyfin plugin repository manifest.")
    parser.add_argument("artifact", type=Path, help="Release zip file path.")
    parser.add_argument("--tag", required=True, help="Release tag, for example v1.0.0.")
    parser.add_argument("--repo", default=os.environ.get("GITHUB_REPOSITORY"), help="GitHub repo in owner/name form.")
    parser.add_argument("--owner", default=os.environ.get("GITHUB_REPOSITORY_OWNER"), help="Manifest owner field.")
    parser.add_argument("--target-abi", default=os.environ.get("TARGET_ABI", "10.9.0.0"))
    parser.add_argument("--changelog-file")
    parser.add_argument("--output", default="manifest.json")
    parser.add_argument("--cn-output", default="manifest_cn.json")
    parser.add_argument("--cn-domain", default=os.environ.get("CN_DOMAIN", "https://ghfast.top"))
    args = parser.parse_args()

    if not args.repo or "/" not in args.repo:
        raise SystemExit("--repo must be provided as owner/repository")

    owner = args.owner or args.repo.split("/", 1)[0]
    artifact = args.artifact.resolve()
    changelog = read_changelog(args.changelog_file)
    version_entry = build_version_entry(artifact, args.repo, args.tag, args.target_abi, changelog)
    manifest = load_existing_manifest(args.repo, owner)
    manifest = update_manifest(manifest, owner, version_entry)

    write_json(Path(args.output), manifest)
    write_cn_manifest(Path(args.cn_output), manifest, args.cn_domain)


if __name__ == "__main__":
    main()