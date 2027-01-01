import re
import struct
import unittest
from pathlib import Path
from xml.etree import ElementTree

from check import ROOT, feature, module, version, check, validate


class DeliveryTests(unittest.TestCase):
    def test_inventory_and_translations(self):
        check()
        self.assertEqual(feature,"UnlimitedOffline")
        core = ROOT / "src" / (module + ".Core")
        keys = validate((core / "Words.tsv").read_text("utf8"))
        required = {"close","title","limit","base","unlimited","hint","checkpoint","progress",
                    "ready","saved","running","done","settings.error","recovery.error","eta","days"}
        self.assertTrue(required <= keys, required - keys)
        combined = "\n".join(p.read_text("utf8") for p in core.glob("*.cs"))
        calls = set(re.findall(r'(?:text|words)(?:\.Format\(|\[)"([a-z][a-z0-9_.]*)"',combined))
        self.assertTrue(calls <= keys, calls-keys)
        self.assertIn('PanelHost.Start("UnlimitedOffline",',combined.replace(" ",""))
        self.assertRegex(combined,r"\bKey\.F6\b")

    def test_bilingual_offline_guides(self):
        for file in ("README.md","README.zh-CN.md"):
            guide = (ROOT / file).read_text("utf8")
            for token in ("## English","## 简体中文","install.cmd","uninstall.cmd","media/cover.png",
                          "F6","Windows","Esc","自动查找","automatically","v"+version,"游戏截图","Screenshots",
                          "7","30","90","settings.json","aurora_offline","本地","local save"):
                self.assertIn(token,guide)
            repo = "https://github.com/transbot/Melvor2Aurora-" + feature
            self.assertIn(repo+"/releases/latest",guide)
            self.assertIn(repo+f"/releases/download/v{version}/Melvor2Aurora-{feature}-{version}-win64.zip",guide)
            self.assertNotRegex(guide, "Local preview|本地预览")
            shots = {p.relative_to(ROOT).as_posix() for p in (ROOT / "media/screenshots").glob("*.png")}
            self.assertGreaterEqual(len(shots), 2)
            self.assertTrue({"media/screenshots/zh_CN.png","media/screenshots/en_GB.png"} <= shots)
            self.assertCountEqual(re.findall(r"\[!\[[^\]\n]+\]\((media/screenshots/[^)]+\.png)\)\]\(\1\)", guide),shots)
            for shot in shots:
                self.image_size(shot,1280,800)

    def image_size(self,file,w,h):
        data = (ROOT / file).read_bytes()
        self.assertEqual(data[:8],b"\x89PNG\r\n\x1a\n")
        self.assertEqual(struct.unpack(">II",data[16:24]),(w,h))

    def test_consistent_cover(self):
        self.image_size("media/cover.png",1600,900)

    def test_single_package(self):
        build=(ROOT / "build.ps1").read_text("utf-8-sig")
        self.assertEqual(build.count("New-AuroraPackage @spec"),1)
        for step in ("check.py","unittest","Logic.csproj","-win64.zip","Cover = $true"):
            self.assertIn(step,build)
        project=ElementTree.parse(ROOT / "src" / (module + ".Core") / (module + ".Core.csproj"))
        self.assertEqual(project.findtext("PropertyGroup/AssemblyName"),module+".Core")
        for ref in project.findall("ItemGroup/Reference"):
            self.assertEqual(ref.findtext("Private").lower(), "false")
        self.assertEqual({x.get("Include") for x in project.findall("ItemGroup/Reference")},
                         {"GodotSharp","GamesByMalcs.Melvor2"})

    def test_read_only_checks(self):
        workflow = (ROOT / ".github/workflows/verify.yml").read_text("utf8")
        self.assertRegex(workflow,r"contents:\s*read")
        self.assertNotRegex(workflow,r"pull_request_target|:\s*write\b|secrets\.")
        self.assertIn("persist-credentials: false",workflow)
        self.assertIn("unittest discover",workflow)
        self.assertRegex(workflow,r"actions/checkout@[a-f0-9]{40}")


if __name__ == "__main__":
    unittest.main()
