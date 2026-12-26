"""Run a pinned verifier against a committed plugin checkout without modifying it."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile


def check(condition, reason):
    if not condition:
        raise SystemExit("AutoVerify refused: " + reason)


def git(repo, *args):
    return subprocess.check_output(["git", "-C", str(repo), *args]).decode("utf-8").strip()


def digest(data):
    return hashlib.sha256(data.removeprefix(b"\xef\xbb\xbf").replace(b"\r\n", b"\n")).hexdigest()


def verify(args):
    source = args.repo.resolve(strict=True)
    out = args.evidence.resolve()
    check(not out.is_relative_to(source), "choose an evidence directory outside the checkout")
    profile = json.loads((Path(__file__).parent / "profile.json").read_text(encoding="utf-8"))
    base, tools = profile["trusted_base"], profile["tools"]
    source_sha = git(source, "rev-parse", "HEAD")
    branch = git(source, "rev-parse", "--abbrev-ref", "HEAD")
    check(git(source, "rev-parse", "--show-prefix") == "", "use the repository root")
    check(not git(source, "status", "--porcelain"), "commit or isolate working changes before checking HEAD")
    check(re.fullmatch("[0-9a-f]{40}", args.pin), "the runner must be pinned to a full Git commit")
    if subprocess.run(["git", "-C", str(source), "cat-file", "-e", args.pin + "^{commit}"]).returncode:
        check(False, "missing pinned action. Use a full clone and fetch tags from the owner")
    for name in ("profile.json", "verify.py", "action.yml"):
        pinned = subprocess.check_output(["git", "-C", str(source), "show", args.pin + ":" + name])
        check(digest(pinned) == digest((Path(__file__).parent / name).read_bytes()), "runner mismatch in " + name)
    check(git(source, "merge-base", tools, source_sha) == tools, "wrong project or incomplete history")
    check(git(source, "merge-base", base, tools) == base, "unexpected evaluator history")
    check(branch != "main" or args.allow_main, "local main requires an explicit --allow-main")

    # Check the few files that differ between a deployable tree and its test harness.
    # Every other tracked file stays intact and is subject to the original G1 checks.
    wrapper = ".github/workflows/autoverify.yml"
    raw = (source / wrapper).read_bytes().replace(args.pin.encode(), b"RUNNER_PIN")
    check(digest(raw) == profile["workflow_sha256"], "workflow content or pin changed")
    for name, blob in profile["bridges"].items():
        check(git(source, "rev-parse", "HEAD:" + name) == blob, "review required for " + name)
    assets = profile["assets"]
    check(not git(source, "ls-tree", "-r", "--name-only", "HEAD", "--", *assets),
          "the plugin contains files reserved for the external verifier")
    if not os.environ.get("PROCESSOR_ARCHITECTURE"):
        arch = subprocess.check_output(["powershell", "-NoProfile", "-Command",
            "[System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()"], text=True).strip()
        if arch == "X64":
            os.environ.setdefault("PROCESSOR_ARCHITECTURE", "AMD64")
    os.environ.setdefault("OS", "Windows_NT")
    os.environ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    os.environ["DOTNET_NOLOGO"] = "1"
    sdk = subprocess.check_output(["dotnet", "--version"], cwd=source, text=True).strip()
    check(re.fullmatch(r"8\.0\.\d+", sdk), "expected .NET 8 SDK, got " + sdk)
    out.mkdir(parents=True, exist_ok=False)
    print(f"AutoVerify .NET {sdk} | source {source_sha} | trusted base {base}", flush=True)
    with tempfile.TemporaryDirectory(prefix="av-", dir=out.parent) as scratch:
        temp = Path(scratch)
        repo = temp / "repo"
        subprocess.run(["git", "clone", "-q", "--no-checkout", "--no-hardlinks", str(source), str(repo)], check=True)
        if branch == "HEAD":
            git(repo, "checkout", "-q", "--detach", source_sha)
        else:
            git(repo, "checkout", "-q", "-B", branch, source_sha)
        git(repo, "restore", "--source=" + tools, "--staged", "--worktree", "--",
            *assets, *profile["bridges"], wrapper)
        # This private child commit binds the candidate to the exact, versioned harness.
        # It is never pushed. Keep both IDs in the evidence alongside the unchanged verdict.
        git(repo, "-c", "user.name=AutoVerify", "-c", "user.email=autoverify@localhost",
            "-c", "commit.gpgsign=false", "commit", "-q", "-m", "Verification harness for " + source_sha)
        checked = git(repo, "rev-parse", "HEAD")
        check(git(repo, "rev-parse", "HEAD^") == source_sha, "candidate parent changed")
        changes = git(repo, "diff", "--no-renames", "--name-only", base, checked, "--",
                      ":(exclude)AutoVerify/experiment.json", ":(exclude)AutoVerify/lessons.md").splitlines()
        experiment = json.loads((repo / "AutoVerify/experiment.json").read_text(encoding="utf-8-sig"))
        check(set(changes) <= set(experiment["allowed_paths"]), "out-of-scope changes " + ", ".join(changes))
        binding = dict(source_commit_sha=source_sha, source_tree=git(repo, "rev-parse", "HEAD^:"), branch=branch,
                       harness_commit_sha=checked, harness_tree=git(repo, "rev-parse", "HEAD:"),
                       runner=args.pin, trusted_base_sha=base, tools_commit=tools, sdk=sdk, changed_files=changes)
        (out / "source.json").write_text(json.dumps(binding, indent=2), encoding="utf-8")
        print(f"Verification checkout {checked} | source changes {changes}", flush=True)
        local = Path(__file__).parent / "files" / "AutoVerify" / "verify.ps1"
        script = local.read_bytes() if local.is_file() else subprocess.check_output(
            ["git", "-C", str(repo), "show", base + ":AutoVerify/verify.ps1"])
        check(digest(script) == profile["evaluator_sha256"], "trusted evaluator checksum mismatch")
        subprocess.run(["dotnet", "tool", "restore"], cwd=repo, check=True)
        if profile["helper"]:
            subprocess.run(["dotnet", "build", "src/EtabsWindAutomation.SmokeTests/EtabsWindAutomation.SmokeTests.csproj",
                            "-c", "Release", "--nologo"], cwd=repo, check=True)
        cmd = ["powershell", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File"]
        if args.desktop:
            check(os.environ.get("GITHUB_EVENT_NAME") == "workflow_dispatch" and
                  os.environ.get("GITHUB_ACTIONS") == "true", "desktop checks require the licensed manual job")
            folder = "OptiStruct-TrustedEvaluator" if profile["helper"] else "OptiStruct-TrustedEvaluator-Foundation"
            launcher = Path("C:/") / folder / "run-trusted-evaluator.ps1"
            check(launcher.is_file() and digest(launcher.read_bytes()) == profile["launcher_sha256"],
                  "missing or unrecognized licensed runner launcher")
            cmd += [str(launcher), "-TargetRepo", str(repo), "-ChangeScope", "all"]
            if profile["helper"]:
                cmd += ["-EtabsPid", str(args.etabs_pid), "-IncludePrivateHoldout"]
        else:
            runner = temp / "verify.ps1"
            runner.write_bytes(script)
            cmd += [str(runner), "-RepoRootOverride", str(repo), "-EvidenceRoot", str(out),
                    "-ExpectedEvaluatorSha256", profile["evaluator_sha256"], "-IsolatedExecution",
                    "-ChangeScope", "engine", "-CiOfflineOnly"]
        cmd += ["-Mode", "verify", "-TrustedBase", base]
        if args.allow_main:
            cmd += ["-AllowOnMain"]
        code = subprocess.run(cmd, cwd=repo).returncode
        if not args.desktop:
            reports = list(out.glob("runs/*/verdict.json"))
            check(len(reports) == 1, "missing or ambiguous verdict")
            report = reports[0]
            check(hashlib.sha256(report.read_bytes()).hexdigest() == report.with_suffix(".json.sha256").read_text().split()[0],
                  "verdict checksum mismatch")
            v = json.loads(report.read_text(encoding="utf-8-sig"))
            check(v["source_commit_sha"] == checked and v["trusted_base_sha"] == base and v["isolated_execution"]
                  and v["release_qualification"] == "CANDIDATE_ONLY_NOT_QUALIFIED_FOR_PRODUCTION_RELEASE",
                  "evaluator identity or release hold mismatch")
            check(code == {"PASS": 0, "FAIL": 1, "BLOCKED": 2}[v["overall_verdict"]], "exit status mismatch")
        if code == 2:
            print("::warning::AutoVerify BLOCKED. Review the outstanding gates. Release remains on hold.")
        return code


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", type=Path, required=True)
    parser.add_argument("--evidence", type=Path, required=True)
    parser.add_argument("--pin", required=True)
    parser.add_argument("--allow-main", action="store_true")
    parser.add_argument("--desktop", action="store_true")
    parser.add_argument("--etabs-pid", type=int, default=0)
    sys.exit(verify(parser.parse_args()))

