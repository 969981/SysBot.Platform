import unittest
from analyze_freeze_profile import PROFILE, LOCK, load, summarize

def fixture(**changes):
    p=dict.fromkeys(PROFILE,0)
    p.update(epoch=1,loops=2,active_loops=2,attach_attempts=2,attach_success=2,heap_queries=2,
             legacy_cycles=2,guard_checks=4,svc_calls=4,bytes_attempted=16,bytes_svc_success=16,
             attach_ns=100,heap_ns=100,detach_ns=100,guard_ns=100,stop_ns=100,stop_checks=4,
             svc_ns=400,execute_ns=700,hold_ns=1100,wait_ns=20,active_blocks=2)
    p.update(changes)
    return "prefix FreezeProfileV1 "+" ".join(f"{k}={v}" for k,v in p.items())

def lock(**changes):
    p=dict.fromkeys(LOCK,0)
    p.update(epoch=1,read_calls=2,read_wait_ns=100,read_hold_ns=300,read_max_wait_ns=80,read_max_hold_ns=200)
    p.update(changes)
    return "FreezeLockProfileV1 "+" ".join(f"{k}={v}" for k,v in p.items())

class ProfileTests(unittest.TestCase):
    def test_paired(self):
        row=load(fixture()+"\n"+lock())[-1]
        m=summarize(row,2)["metrics"]
        self.assertEqual(m["svc_calls_per_cycle"],2)
        self.assertEqual(m["svc_success_bytes_per_second"],8)
        self.assertAlmostEqual(m["mean_dispatch_read_wait_us"],.05)
        self.assertAlmostEqual(m["svc_share_of_execute"],4/7)
    def test_zero(self):
        p=dict.fromkeys(PROFILE,0);p["epoch"]=1
        row=load("FreezeProfileV1 "+" ".join(f"{k}={v}" for k,v in p.items()))[-1]
        self.assertIsNone(summarize(row)["metrics"]["mean_svc_us"])
    def test_reject_invalid(self):
        for text in (fixture(svc_calls=3),fixture(svc_failed=5),fixture(hold_ns=1),fixture(bytes_svc_success=17),
                     fixture()+" guard_checks=4",fixture().replace("epoch=1","epoch=-1"),fixture().replace(" loops=2",""),
                     fixture()+"\n"+lock(epoch=2),lock(),fixture()+"\n"+fixture(loops=1),fixture(epoch=2)+"\n"+fixture()):
            with self.subTest(text=text),self.assertRaises(ValueError):load(text)
    def test_missing_lock_and_disabled_rate(self):
        row=load(fixture(enabled=1))[-1]
        self.assertIsNone(row["lock"])
        with self.assertRaises(ValueError):summarize(row,10)
    def test_mixed(self):
        row=load(fixture(legacy_cycles=1,batch_cycles=1))[-1]
        self.assertEqual(summarize(row)["metrics"]["mode"],"mixed")

if __name__=="__main__":
    unittest.main()
