"""Read-only checks of serialized script fields and Blueprinter patch member paths.

Requires UnityPy and a schema produced by Tools/Audits/Export-GameSchema.ps1.
This does not replace an in-game flight or multiplayer test.
"""
import argparse
import hashlib
import json
import re
from collections import Counter
from pathlib import Path

import UnityPy

# Members that Nuclear Option 0.35 removed and the published 0.34 aircraft bundle still
# serializes. Unity drops the stale values on load and Plugin/BundleMigration.cs rebuilds
# what they described. Array indexes read "[n]". The counts are exact: a member the
# plugin does not migrate, or a different number of them, still fails.
PLUGIN_MIGRATED_MEMBERS = {
    # Loadouts: rebuilt as 0.35 mounts from the same weapon references.
    "Missing serialized field: AircraftParameters.loadouts": 1,
    "Missing patch member: AircraftParameters.loadouts[n] (loadouts[n].weapons[n])": 57,
    "Missing patch member: NuclearOption.SavedMission.Loadout.weapons[n] "
    "(StandardLoadouts[n].loadout.weapons[n])": 57,
    # Engine sound: rewired to the 0.35 spool, intake and airflow sources.
    "Missing serialized field: Turbojet.turbineAudio": 2,
    "Missing serialized field: Turbojet.turbineMaxPitch": 2,
    "Missing serialized field: JetNozzle.thrustAudio": 2,
    "Missing serialized field: JetNozzle.thrustMaxVolume": 2,
    # Autopilot: carried over as the 0.35 bank limit.
    "Missing serialized field: AutopilotPlane.preventInvertedFlight": 1,
    # Had no effect on 0.34 (a limiter the game never read, empty controller
    # references); there is nothing to carry over.
    "Missing serialized field: AutopilotPlane.aoaLimiter": 1,
    "Missing serialized field: Aircraft.relaxedStabilityController": 1,
    "Missing serialized field: Pilot.relaxedStabilityController": 1,
}
# What an audited plugin must contain before those members are accepted.
PLUGIN_MIGRATION_PATCH_TARGET = "Blueprinter.MemberPathSetter.TryApply"
PLUGIN_MIGRATION_FIELDS = ("Turbojet.turbineSpoolAudio", "Aircraft.useDirectionalAudio",
                           "AutopilotPlane.bankLimit")


def plugin_migrates(plugin_report):
    """True if a Test-GameCompatibility.ps1 report shows the 0.35 bundle migration."""
    targets = {patch["target"] for patch in plugin_report.get("patches", [])}
    fields = {f"{item['type']}.{item['field']}" for item in plugin_report.get("reflectedFields", [])}
    return PLUGIN_MIGRATION_PATCH_TARGET in targets and fields.issuperset(PLUGIN_MIGRATION_FIELDS)


def audit(bundle_path, schema_path, plugin_migrated=False):
    schema = json.loads(Path(schema_path).read_text(encoding="utf-8-sig"))
    types = schema["types"]
    env = UnityPy.load(str(bundle_path))
    failures = []
    scripts = {}
    field_checks = 0
    path_checks = 0

    def member(type_name, name, properties=False):
        while type_name in types:
            info = types[type_name]
            if name in info["fields"]:
                return info["fields"][name]
            if properties and name in info["properties"]:
                return info["properties"][name]
            type_name = info["baseType"]
        return None

    def qualified(name):
        return name.split(",", 1)[0].strip().replace("+", "/")

    for obj in env.objects:
        if obj.type.name != "MonoScript":
            continue
        data = obj.read_typetree()
        name = ".".join(filter(None, (data["m_Namespace"], data["m_ClassName"])))
        scripts[obj.path_id] = name
        if name not in types:
            failures.append(f"Missing script type: {name}")

    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        data = obj.read_typetree()
        script = scripts.get(data["m_Script"]["m_PathID"])
        if not script:
            failures.append(f"Unresolved script on object {obj.path_id}")
            continue
        for key in data:
            # These fields belong to Unity's native Object/Behaviour serialization.
            if key.startswith("m_"):
                continue
            field_checks += 1
            if member(script, key) is None:
                failures.append(f"Missing serialized field: {script}.{key}")

    manifests = [json.loads(o.read_typetree()["m_Script"]) for o in env.objects
                 if o.type.name == "TextAsset" and o.read_typetree()["m_Name"] == "patch_manifest"]
    if len(manifests) != 1:
        raise ValueError("Expected exactly one Blueprinter patch manifest")
    manifest = manifests[0]

    def visit(value):
        nonlocal path_checks
        if isinstance(value, list):
            for item in value:
                visit(item)
        elif isinstance(value, dict):
            if "memberPath" in value and value["memberPath"]:
                path_checks += 1
                type_name = qualified(value.get("componentType") or value.get("asset", {}).get("type", ""))
                path = value["memberPath"]
                # Blueprinter's PatchRunner strips this selector before
                # setting AudioSource.outputAudioMixerGroup.
                if path.startswith("outputAudioMixerGroup::"):
                    path, group = path.split("::", 1)
                    if not group:
                        failures.append("Empty AudioMixer group selector")
                for part in path.split("."):
                    match = re.fullmatch(r"([^\[\]]+)((?:\[\d+\])*)", part)
                    if not match:
                        failures.append(f"Unsupported member path: {value['memberPath']}")
                        break
                    result = member(type_name, match[1], properties=True)
                    if result is None:
                        failures.append(f"Missing patch member: {type_name}.{part} ({value['memberPath']})")
                        break
                    for _ in re.findall(r"\[\d+\]", match[2]):
                        if result.endswith("[]"):
                            result = result[:-2]
                        elif result.startswith("System.Collections.Generic.List`1<") and result.endswith(">"):
                            result = result[result.index("<") + 1:-1]
                        else:
                            failures.append(f"Patch indexes non-list type: {result}")
                    type_name = result
            for key, item in value.items():
                if key == "payloadJson" and isinstance(item, str):
                    visit(json.loads(item))
                else:
                    visit(item)

    visit(manifest)
    migrated = {}
    if plugin_migrated:
        def generic(failure):
            return re.sub(r"\[\d+\]", "[n]", failure)

        counts = Counter(generic(failure) for failure in failures)
        migrated = {key: count for key, count in sorted(counts.items())
                    if PLUGIN_MIGRATED_MEMBERS.get(key) == count}
        failures = [failure for failure in failures if generic(failure) not in migrated]
    with open(bundle_path, "rb") as stream:
        bundle_hash = hashlib.file_digest(stream, "sha256").hexdigest()
    return {
        "result": "FAIL" if failures else "PASS",
        "method": "Static serialized-field and Blueprinter member-path checks; no runtime flight validation.",
        "bundleSha256": bundle_hash,
        "gameAssemblySha256": schema["gameAssemblySha256"],
        "modVersion": manifest["modVersion"],
        "objectCount": len(env.objects),
        "scriptTypes": len(scripts),
        "serializedFieldChecks": field_checks,
        "patchMemberPathChecks": path_checks,
        "pluginMigratedMembers": migrated,
        "failures": failures,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bundle", type=Path)
    parser.add_argument("schema", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--plugin-report", type=Path,
                        help="Test-GameCompatibility.ps1 report of the plugin the bundle ships with; "
                             "accepts the removed members that plugin migrates at runtime")
    args = parser.parse_args()
    plugin_migrated = bool(args.plugin_report) and plugin_migrates(
        json.loads(args.plugin_report.read_text(encoding="utf-8-sig")))
    report = audit(args.bundle, args.schema, plugin_migrated)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, indent=2))
    if report["failures"]:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
