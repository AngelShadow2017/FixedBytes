"""Build a local analyzer package, a Unity import and a source distribution."""
import io
import pathlib
import re
import subprocess
import tarfile
import zipfile
import xml.etree.ElementTree as ET

root = pathlib.Path(__file__).resolve().parent.parent
dist = root / "dist"
dist.mkdir(exist_ok=True)
subprocess.run(["dotnet", "pack", "Generator", "-c", "Release", "-o", str(dist)],
               cwd=root, check=True)
dll = root / "Generator/bin/Release/netstandard2.0/FixedBytes.Generator.dll"
version = ET.parse(root / "Generator/FixedBytes.Generator.csproj").findtext("PropertyGroup/Version")
nuget = dist / f"FixedBytes.Generator.{version}.nupkg"
with zipfile.ZipFile(nuget) as archive:
    assert archive.read("analyzers/dotnet/cs/" + dll.name) == dll.read_bytes()
    assert not any(name.startswith("lib/") for name in archive.namelist())

assets = {
    "Assets/FixedBytes.meta": (root / "Packaging/FixedBytes.meta").read_bytes(),
    "Assets/FixedBytes/" + dll.name: dll.read_bytes(),
    "Assets/FixedBytes/" + dll.name + ".meta": (root / "Packaging" / (dll.name + ".meta")).read_bytes(),
}
for path, data in assets.items():
    output = root / "Unity" / path
    output.parent.mkdir(exist_ok=True, parents=True)
    output.write_bytes(data)
unity = dist / "FixedBytes.unitypackage"
with tarfile.open(unity, "w:gz", format=tarfile.USTAR_FORMAT) as archive:
    for path, data in assets.items():
        if not path.endswith(".meta"):
            continue
        guid = re.search(rb"guid: ([0-9a-f]{32})", data).group(1).decode("ascii")
        entries = {"asset.meta": data, "pathname": path[:-5].encode()}
        if path[:-5] in assets:
            entries["asset"] = assets[path[:-5]]
        directory = tarfile.TarInfo(guid)
        directory.type, directory.mode = tarfile.DIRTYPE, 0o755
        archive.addfile(directory)
        for name, content in entries.items():
            info = tarfile.TarInfo(guid + "/" + name)
            info.size, info.mode = len(content), 0o644
            archive.addfile(info, io.BytesIO(content))

with tarfile.open(unity) as archive:
    for item in archive:
        if item.name.endswith("/pathname"):
            folder = item.name[:-8]
            path = archive.extractfile(item).read().decode()
            assert archive.extractfile(folder + "asset.meta").read() == assets[path + ".meta"]
            if path.endswith(".dll"):
                assert archive.extractfile(folder + "asset").read() == dll.read_bytes()

bundle = dist / "FixedBytes.zip"
with zipfile.ZipFile(bundle, "w", zipfile.ZIP_DEFLATED) as archive:
    for folder in ["Generator", "Tests", "Verification", "Packaging", "Samples"]:
        for file in sorted((root / folder).rglob("*")):
            relative = file.relative_to(root)
            if file.is_file() and not set(relative.parts) & {"bin", "obj", "__pycache__"}:
                archive.write(file, str(relative))
    for file in ["README.md", "TESTS.md", ".gitignore", "FixedBytes.sln"]:
        archive.write(root / file, file)
    for name, data in assets.items():
        archive.writestr("Unity/" + name, data)
    for file in (unity, nuget):
        archive.write(file, "dist/" + file.name)
with zipfile.ZipFile(bundle) as archive:
    assert archive.testzip() is None
print("Built and verified", bundle)
