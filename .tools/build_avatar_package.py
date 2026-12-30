# アバター用の unitypackage を作る。
#   python .tools/build_avatar_package.py <アバターのキー> <出力フォルダー> (--creator creator.mjs | --base 前のインストーラー.unitypackage | --no-installer) [--install <Unity プロジェクト>]
# 中身:
#   1. VPMPackageAutoInstaller (anatawa12 氏、MIT) … コア (jp.illusive-isc.reframe-ma-rebuild) が coreMin 以上で入っていれば何もしない、無いか古ければ入れる
#   2. アバターの設定 … Assets/ReFrameMARebuild/<キー>/ (Editor/ に定義のスクリプトと asmdef、ひな形をまとめた Templates.bytes)
# 設定の asmdef は、コアが coreMin 以上で入るまでコンパイルされない (versionDefines + defineConstraints)。
# --install は、作った設定を Unity プロジェクトの Assets へそのまま置く (開発用)。
import sys, os, io, json, gzip, zlib, struct, tarfile, hashlib, subprocess, tempfile, argparse, time

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CORE_ID = "jp.illusive-isc.reframe-ma-rebuild"
REPOS = ["https://reframe.illusive-isc.jp/vpm/index.json", "https://vpm.nadena.dev/vpm.json",
         "https://vpm.anatawa12.com/vpm.json", "https://lilxyzw.github.io/vpm-repos/vpm.json"]
ROOT = "Assets/ReFrameMARebuild"

def guid(s): return hashlib.md5(("reframe-ma-rebuild/avatar/" + s).encode()).hexdigest()

def meta(g, path, folder=False):
    head = "fileFormatVersion: 2\nguid: %s\n" % g
    if folder: return head + "folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
    if path.endswith(".cs"): return head + "MonoImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  defaultReferences: []\n  executionOrder: 0\n  icon: {instanceID: 0}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
    if path.endswith(".asmdef"): return head + "AssemblyDefinitionImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
    return head + "TextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n"

def pack_templates(folder):
    files = []
    for d, _, names in os.walk(folder):
        for n in names:
            p = os.path.join(d, n); files.append((os.path.relpath(p, folder).replace("\\", "/"), open(p, "rb").read()))
    files.sort()
    out = io.BytesIO(); out.write(b"MART"); out.write(struct.pack("<i", len(files)))
    for rel, data in files:
        r = rel.encode("utf8"); out.write(struct.pack("<i", len(r))); out.write(r); out.write(struct.pack("<i", len(data))); out.write(data)
    return out.getvalue(), len(files)

def assets(key):
    """(プロジェクト内のパス, GUID, 中身 または None=フォルダー) の一覧。"""
    src = os.path.join(HERE, ".avatars", key)
    out = [(ROOT, guid("root"), None), (ROOT + "/" + key, guid(key), None), (ROOT + "/" + key + "/Editor", guid(key + "/Editor"), None)]
    for n in sorted(os.listdir(os.path.join(src, "Module"))):
        if n.endswith(".meta"): continue
        out.append((ROOT + "/" + key + "/Editor/" + n, guid(key + "/" + n), open(os.path.join(src, "Module", n), "rb").read()))
    data, count = pack_templates(os.path.join(src, "Templates"))
    out.append((ROOT + "/" + key + "/Templates.bytes", guid(key + "/Templates.bytes"), data))
    return out, count

def add(tar, name, data):
    info = tarfile.TarInfo(name); info.size = len(data); info.mtime = int(time.time()); info.mode = 0o644
    tar.addfile(info, io.BytesIO(data))

def write_gz(path, tar_bytes):
    co = zlib.compressobj(9, zlib.DEFLATED, -15)
    body = co.compress(tar_bytes) + co.flush()
    with open(path, "wb") as f:
        f.write(b"\x1f\x8b\x08\x08" + b"\0\0\0\0" + b"\x00\xff" + b"archtemp.tar\0")
        f.write(body); f.write(struct.pack("<II", zlib.crc32(tar_bytes) & 0xffffffff, len(tar_bytes) & 0xffffffff))

def main():
    ap = argparse.ArgumentParser(); ap.add_argument("key"); ap.add_argument("out"); ap.add_argument("--creator"); ap.add_argument("--base"); ap.add_argument("--install"); ap.add_argument("--no-installer", action="store_true")
    a = ap.parse_args()
    conf = json.load(open(os.path.join(HERE, ".avatars", a.key, "avatar.json"), encoding="utf8"))
    core = json.load(open(os.path.join(HERE, "package.json"), encoding="utf8"))["version"]
    items, count = assets(a.key)
    if a.install:
        for path, g, data in items:
            dst = os.path.join(a.install, path)
            if data is None: os.makedirs(dst, exist_ok=True)
            else:
                os.makedirs(os.path.dirname(dst), exist_ok=True); open(dst, "wb").write(data)
            if not os.path.exists(dst + ".meta"): open(dst + ".meta", "w", encoding="utf8", newline="\n").write(meta(g, path, data is None))
        print("設定を置きました:", os.path.join(a.install, ROOT, a.key))
    base = b""
    if not a.no_installer:
        config = json.dumps({"vpmDependencies": {CORE_ID: ">=" + conf["coreMin"]}, "vpmRepositories": REPOS}, separators=(",", ":")).encode("utf8")
        if a.base:
            # 前に creator.mjs で作ったインストーラーを土台にして、config.json だけ書き換える
            src = tarfile.open(fileobj=io.BytesIO(gzip.decompress(open(a.base, "rb").read())))
            cfg_dir = [os.path.dirname(m.name) for m in src.getmembers() if m.name.endswith("/pathname") and src.extractfile(m).read().decode("utf8").endswith("/config.json")]
            if len(cfg_dir) != 1: sys.exit("--base の中に config.json が見つかりません")
            tmp_buf = io.BytesIO()
            with tarfile.open(fileobj=tmp_buf, mode="w", format=tarfile.USTAR_FORMAT) as dst:
                for m in src.getmembers():
                    if m.name == cfg_dir[0] + "/asset": m.size = len(config); dst.addfile(m, io.BytesIO(config))
                    else: dst.addfile(m, src.extractfile(m) if m.isfile() else None)
            base = tmp_buf.getvalue()
        elif not a.creator or not os.path.exists(a.creator): sys.exit("--creator に creator.mjs、または --base に前に作ったインストーラーの unitypackage を指定してください")
        else:
          with tempfile.TemporaryDirectory() as tmp:
            cfg = os.path.join(tmp, "config.json"); pkg = os.path.join(tmp, "installer.unitypackage")
            open(cfg, "wb").write(config)
            subprocess.run(["node", a.creator, cfg, pkg], check=True)
            base = gzip.decompress(open(pkg, "rb").read())
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w", format=tarfile.USTAR_FORMAT) as tar:
        if base:
            with tarfile.open(fileobj=io.BytesIO(base)) as old:
                for m in old.getmembers(): tar.addfile(m, old.extractfile(m) if m.isfile() else None)
        for path, g, data in items:
            d = tarfile.TarInfo("./" + g); d.type = tarfile.DIRTYPE; d.mode = 0o755; d.mtime = int(time.time()); tar.addfile(d)
            if data is not None: add(tar, "./" + g + "/asset", data)
            add(tar, "./" + g + "/asset.meta", meta(g, path, data is None).encode("utf8"))
            add(tar, "./" + g + "/pathname", path.encode("utf8"))
    os.makedirs(a.out, exist_ok=True)
    name = "%s_%s%s.unitypackage" % (conf["file"], core, "" if base else "_設定だけ")
    out = os.path.join(a.out, name); write_gz(out, buf.getvalue())
    print("%s (%d bytes) コアの下限 %s・ひな形 %d ファイル・設定 %d 項目%s" % (out, os.path.getsize(out), conf["coreMin"], count, len(items), "" if base else "・インストーラーなし"))

main()
