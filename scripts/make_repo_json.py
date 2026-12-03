#!/usr/bin/env python3
"""Updates this plugin's entry in a Dalamud custom plugin repository file (repo.json).

Usage: make_repo_json.py [--testing] <packaged manifest> <repo.json>

The packaged manifest is the <InternalName>.json that DalamudPackager puts next to latest.zip. The plugin's
entry in repo.json is derived from it, so the plugin's .json and .csproj stay the only places to edit.

repo.json lives in the shared EvolvedXIV/releases repository and may list several plugins: only the entry with the
same InternalName is touched (or appended if missing). Fields of that entry that this script does not generate,
such as IconUrl, are kept. Running it again for an unchanged version leaves the file byte-for-byte the same.

Two channels:
- stable (default): the release v<version>. Everyone gets it. The testing fields follow it too, unless the entry
  already offers a newer testing version, which is kept.
- --testing: the release v<version>-testing. Only TestingAssemblyVersion, TestingDalamudApiLevel and
  DownloadLinkTesting change, so only players who opted in to this plugin's testing builds get it (Dalamud offers it
  when it is newer than AssemblyVersion).
  A plugin with no stable release yet gets a testing-only entry (IsTestingExclusive "True", every version field and
  link on the testing build): only players with testing builds turned on see it. Its next testing release updates the
  whole entry, and its first stable release turns it into a normal entry.

IconUrl, when the manifest has one, is copied into the entry.
"""
import json
import sys
import time

TESTING_FIELDS = ("TestingAssemblyVersion", "TestingDalamudApiLevel", "DownloadLinkTesting")


def version_key(version: str) -> tuple:
    return tuple(int(part) for part in version.split("."))


def download_link(manifest: dict, tag: str) -> str:
    # The release workflow uploads the plugin as <InternalName>.zip.
    return f"{manifest['RepoUrl']}/releases/download/{tag}/{manifest['InternalName']}.zip"


def build_entry(manifest: dict, previous: dict) -> dict:
    version = manifest["AssemblyVersion"]
    download = download_link(manifest, f"v{version}")

    # Keep the timestamp when the version did not change, so that regenerating is a no-op.
    last_update = int(time.time())
    if previous.get("AssemblyVersion") == version and "LastUpdate" in previous:
        last_update = previous["LastUpdate"]

    generated = {
        "Author": manifest["Author"],
        "Name": manifest["Name"],
        "Punchline": manifest["Punchline"],
        "Description": manifest["Description"],
        "Tags": manifest.get("Tags", []),
        "InternalName": manifest["InternalName"],
        "AssemblyVersion": version,
        "TestingAssemblyVersion": version,
        "RepoUrl": manifest["RepoUrl"],
        "ApplicableVersion": manifest.get("ApplicableVersion", "any"),
        "DalamudApiLevel": manifest["DalamudApiLevel"],
        "TestingDalamudApiLevel": manifest["DalamudApiLevel"],
        "IsHide": "False",
        "IsTestingExclusive": "False",
        "DownloadCount": previous.get("DownloadCount", 0),
        "LastUpdate": last_update,
        "DownloadLinkInstall": download,
        "DownloadLinkUpdate": download,
        "DownloadLinkTesting": download,
    }
    if manifest.get("IconUrl"):
        generated["IconUrl"] = manifest["IconUrl"]

    # A testing build newer than this release stays on offer to the players testing it.
    testing = previous.get("TestingAssemblyVersion")
    if testing and version_key(testing) > version_key(version):
        for key in TESTING_FIELDS:
            if key in previous:
                generated[key] = previous[key]

    # Generated fields first, in a fixed order; then anything extra the entry already had (e.g. IconUrl).
    entry = dict(generated)
    for key, value in previous.items():
        if key not in entry:
            entry[key] = value
    return entry


def build_testing_only_entry(manifest: dict, previous: dict) -> dict:
    """An entry for a plugin that has only testing releases: everything points at the testing build."""
    version = manifest["AssemblyVersion"]
    tested = previous.get("TestingAssemblyVersion")
    if tested and version_key(version) < version_key(tested):
        sys.exit(f"Testing version {version} is older than the one already offered ({tested}). Bump <Version> first.")

    entry = build_entry(manifest, {k: v for k, v in previous.items() if k not in TESTING_FIELDS})
    download = download_link(manifest, f"v{version}-testing")
    entry["IsTestingExclusive"] = "True"
    for key in ("DownloadLinkInstall", "DownloadLinkUpdate", "DownloadLinkTesting"):
        entry[key] = download
    return entry


def build_testing_entry(manifest: dict, previous: dict) -> dict:
    if previous.get("IsTestingExclusive") == "True":
        return build_testing_only_entry(manifest, previous)

    version = manifest["AssemblyVersion"]
    stable = previous.get("AssemblyVersion")
    if stable and version_key(version) <= version_key(stable):
        sys.exit(f"Testing version {version} must be newer than the stable version {stable}, "
                 "or Dalamud will not offer it. Bump <Version> first.")

    entry = dict(previous)
    entry["TestingAssemblyVersion"] = version
    entry["TestingDalamudApiLevel"] = manifest["DalamudApiLevel"]
    entry["DownloadLinkTesting"] = download_link(manifest, f"v{version}-testing")
    return entry


def main() -> None:
    args = sys.argv[1:]
    testing = "--testing" in args
    args = [a for a in args if a != "--testing"]
    if len(args) != 2:
        sys.exit(__doc__)

    manifest_path, repo_json_path = args

    with open(manifest_path, encoding="utf-8-sig") as file:
        manifest = json.load(file)

    try:
        with open(repo_json_path, encoding="utf-8-sig") as file:
            entries = json.load(file)
    except FileNotFoundError:
        entries = []

    if not isinstance(entries, list):
        sys.exit(f"{repo_json_path} must contain a JSON array")

    name = manifest["InternalName"]
    index = next(
        (i for i, e in enumerate(entries) if isinstance(e, dict) and e.get("InternalName") == name), None)

    if testing:
        if index is None:
            entries.append(build_testing_only_entry(manifest, {}))
        else:
            entries[index] = build_testing_entry(manifest, entries[index])
    elif index is None:
        entries.append(build_entry(manifest, {}))
    else:
        entries[index] = build_entry(manifest, entries[index])

    with open(repo_json_path, "w", encoding="utf-8", newline="\n") as file:
        json.dump(entries, file, indent=2, ensure_ascii=False)
        file.write("\n")


if __name__ == "__main__":
    main()
