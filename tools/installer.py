"""Build one user-level NSIS installer from the self-contained publish directory."""
from pathlib import Path
import argparse, hashlib, os, struct, subprocess, tempfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
RELEASE = ET.parse(ROOT / "Directory.Build.props").findtext(".//Version")
RIDS = {
    "win-arm64": (0xAA64, "1de2dd43c0345bcb279917af88ff54bc3a00fe178433d0f490f0348f8cb89028"),
    "win-x64": (0x8664, "a85e45ea173c71fba29698c784a2af6173a3baafc522e67b409c3de6c4ad80c7"),
}
def machine(path):
    with open(path, "rb") as exe:
        if exe.read(2) != b"MZ":
            raise ValueError(path)
        exe.seek(0x3c)
        exe.seek(int.from_bytes(exe.read(4), "little"))
        if exe.read(4) != b"PE\0\0":
            raise ValueError(path)
        return int.from_bytes(exe.read(2), "little")

def build(payload, rid, output, compiler):
    payload, output = payload.resolve(strict=True), output.resolve()
    arch, digest = RIDS[rid]
    for exe in ["DamgowaDrive.exe", "Drive.Checks.exe", "coreclr.dll", "wpfgfx_cor3.dll", "tools/rclone.exe"]:
        if machine(payload / exe) != arch:
            raise ValueError("Wrong architecture: " + exe)
    if hashlib.sha256((payload / "tools/rclone.exe").read_bytes()).hexdigest() != digest:
        raise ValueError("Wrong rclone digest")
    for name in ["Assets/DamgowaDrive.ico", "DamgowaDrive.dll", "DamgowaDrive.runtimeconfig.json",
                 "Drive.Core.dll", "licenses/rclone-MIT.txt", "README.md", "Run-Surface-Check.cmd"]:
        if not (payload / name).is_file():
            raise FileNotFoundError(name)
    if output == payload or payload in output.parents:
        raise ValueError("Output must be outside the payload")
    output.mkdir(parents=True, exist_ok=True)
    result = output / f"DamgowaDrive-{RELEASE}-{rid}-Setup.exe"
    commands = [f"!insertmacro ReleaseIcon {chr(i)}" for i in range(ord("D"),ord("Z")+1)]
    files, dirs = [], []
    size = 0
    for entry in sorted(payload.rglob("*")):
        name = str(entry.relative_to(payload)).replace("/", "\\")
        if entry.is_symlink() or any(c in name for c in '$*?"\r\n') or entry.suffix.lower() in {".session",".smb",".bin",".log",".pdb"}:
            raise ValueError("Unexpected payload: " + name)
        if entry.is_dir():
            dirs.append(name)
        else:
            size += entry.stat().st_size
            files.append(name)
    commands.extend(f'Delete "$INSTDIR\\{name}"' for name in files)
    commands.extend(f'RMDir "$INSTDIR\\{name}"' for name in reversed(dirs))
    with tempfile.TemporaryDirectory() as tmp:
        remove = Path(tmp) / "remove.nsh"
        remove.write_text("\n".join(commands)+"\n", encoding="utf-8-sig")
        defs = dict(RID=rid, PAYLOAD=payload, REMOVE=remove, OUTPUT=result, VERSION=RELEASE, KIB=(size+1023)//1024)
        opt = "/" if os.name == "nt" else "-"
        subprocess.run([compiler, opt+"INPUTCHARSET", "UTF8", opt+"WX",
            *(opt+"D"+k+"="+str(v) for k,v in defs.items()), str(ROOT / "tools/setup/Drive.nsi")], check=True)
    print(result.name, len(files), "files", hashlib.sha256(result.read_bytes()).hexdigest())

if __name__ == "__main__":
    cmd = argparse.ArgumentParser(description=__doc__)
    cmd.add_argument("payload", type=Path)
    cmd.add_argument("rid", choices=RIDS)
    cmd.add_argument("output", type=Path)
    cmd.add_argument("--makensis", default="makensis")
    args = cmd.parse_args()
    build(args.payload,args.rid,args.output,args.makensis)
