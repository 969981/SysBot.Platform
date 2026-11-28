from verify_mesosphere_profile import verify,PATHS,COLLECTORS,COLLECTOR_SIZE
def fixture(enabled):
    lines=[]
    if enabled:
        lines.extend(f"00000000 {COLLECTOR_SIZE:x} u ams::kern::dhl_probe::{x}" for x in COLLECTORS)
    for p in PATHS:
        lines.append(f"00000000 10 T ams::kern::{p}int"+(", ams::kern::dhl_probe::Profile*" if enabled else "")+")")
    return lines
assert verify("enabled",fixture(True))["collector_bytes"][COLLECTORS[0]]==COLLECTOR_SIZE
assert verify("disabled",fixture(False))["collector_bytes"][COLLECTORS[0]]==0
for profile,lines in (("enabled",fixture(False)),("disabled",fixture(True)),("enabled",fixture(True)[1:]),("enabled",fixture(True)[:-1])):
    try:verify(profile,lines)
    except ValueError:pass
    else:raise AssertionError("incorrect profile accepted")
print("profile symbol evidence: positive/negative controls passed")
