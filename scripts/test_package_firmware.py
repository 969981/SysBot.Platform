import json
from pathlib import Path
import struct
import tempfile
import unittest
import zipfile
from package_firmware import archive, installation_entries, verify_install, verify_nsp, PREFIX

def nsp():
    strings=b"main\0main.npdm\0"
    a,b=b"NSO0mock",b"METAmeta"
    return b"PFS0"+struct.pack("<III",2,len(strings),0)+struct.pack("<QQII",0,len(a),0,0)+struct.pack("<QQII",len(a),len(b),5,0)+strings+a+b

class PackageTests(unittest.TestCase):
    def test_nsp_valid_and_invalid(self):
        self.assertEqual(verify_nsp(nsp()),["main","main.npdm"])
        for value in [b"",b"not-nsp",nsp()[:-1],nsp().replace(b"NSO0",b"FAIL"),nsp().replace(b"META",b"FAIL")]:
            with self.assertRaises(ValueError):
                verify_nsp(value)
    def test_all_modes_and_deterministic_zip(self):
        toolbox=json.dumps({"tid":"430000000000000B"}).encode()
        for kind, modes in [("legacy-tcp",["wifi"]),("legacy-koi",["wifi","usb"]),("platform",["wifi","usb","wifi2","usb2","dual2"]),("platform-fast",["wifi-event-fast"]),("platform-usb-fast",["usb-fast"]),("platform-native-freeze",["wifi2-write-freeze","usb2-write-freeze","dual2-write-freeze"]),("latest-tcp",["wifi"]),("latest-koi",["wifi","usb"])]:
            for mode in modes:
                entries=installation_entries(kind,mode,nsp(),toolbox)
                self.assertEqual(entries[PREFIX+"flags/boot2.flag"],b"")
                self.assertEqual(entries[PREFIX+"exefs.nsp"],nsp())
                if kind in ("legacy-tcp","latest-tcp"):
                    self.assertNotIn(PREFIX+"config.cfg",entries)
                else:
                    self.assertEqual(entries[PREFIX+"config.cfg"],(mode+"\n").encode())
                with tempfile.TemporaryDirectory() as d:
                    a,b=Path(d)/"a.zip",Path(d)/"b.zip"
                    archive(a,entries); archive(b,entries)
                    verify_install(a,entries)
                    self.assertEqual(a.read_bytes(),b.read_bytes())
                    with zipfile.ZipFile(a,"a") as z:
                        z.writestr("unwanted",b"x")
                    with self.assertRaises(ValueError):
                        verify_install(a,entries)
    def test_fast_package_is_opt_in(self):
        toolbox=b'{"tid":"430000000000000B"}'
        normal=installation_entries("platform","wifi",nsp(),toolbox)
        fast=installation_entries("platform-fast","wifi-event-fast",nsp(),toolbox)
        self.assertEqual(set(normal),set(fast))
        self.assertEqual(fast[PREFIX+"config.cfg"],b"wifi-event-fast\n")
        for key in normal:
            if key!=PREFIX+"config.cfg":
                self.assertEqual(normal[key],fast[key])
        with self.assertRaises(ValueError):
            installation_entries("platform-fast","wifi",nsp(),toolbox)
    def test_usb_fast_is_opt_in(self):
        toolbox=b'{"tid":"430000000000000B"}'
        normal=installation_entries("platform","usb",nsp(),toolbox)
        fast=installation_entries("platform-usb-fast","usb-fast",nsp(),toolbox)
        self.assertEqual(set(normal),set(fast))
        self.assertEqual(fast[PREFIX+"config.cfg"],b"usb-fast\n")
        for key in normal:
            if key!=PREFIX+"config.cfg":
                self.assertEqual(normal[key],fast[key])
        with self.assertRaises(ValueError):
            installation_entries("platform","usb-fast",nsp(),toolbox)
    def test_native_freeze_separate_opt_in(self):
        toolbox=b'{"tid":"430000000000000B"}'
        for prefix in ("wifi2","usb2","dual2"):
            normal=installation_entries("platform",prefix,nsp(),toolbox)
            candidate=installation_entries("platform-native-freeze",prefix+"-write-freeze",nsp(),toolbox)
            self.assertEqual(set(normal),set(candidate))
            for k in normal:
                if k!=PREFIX+"config.cfg":
                    self.assertEqual(normal[k],candidate[k])
            self.assertEqual(candidate[PREFIX+"config.cfg"],(prefix+"-write-freeze\n").encode())
            with self.assertRaises(ValueError):
                installation_entries("platform",prefix+"-write-freeze",nsp(),toolbox)
            with self.assertRaises(ValueError):
                installation_entries("platform-native-freeze",prefix,nsp(),toolbox)
    def test_wrong_mode_and_title(self):
        with self.assertRaises(ValueError):
            installation_entries("legacy-tcp","usb",nsp(),b'{"tid":"430000000000000B"}')
        with self.assertRaises(ValueError):
            installation_entries("platform","usb",nsp(),b'{"tid":"0000000000000000"}')

if __name__=="__main__":
    unittest.main()
