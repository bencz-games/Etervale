#!/usr/bin/env python3
"""Compile and execute the Java session state regression without an Android device."""
import argparse
from pathlib import Path
import subprocess
import tempfile

from build_native import executable


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--jdk", type=Path, required=True)
    args = parser.parse_args()
    jdk = args.jdk.resolve(strict=True) / "bin"
    bridge = Path(__file__).resolve().parents[1] / "EtervaleSDL2Java"
    with tempfile.TemporaryDirectory(prefix="etervale-session-") as temp:
        subprocess.run([executable(jdk, "javac"), "--release", "11", "-Werror", "-d", temp,
                        bridge / "src/org/libsdl/app/ManagedSession.java",
                        bridge / "tests/org/libsdl/app/ManagedSessionTest.java"], check=True)
        subprocess.run([executable(jdk, "java"), "-cp", temp, "org.libsdl.app.ManagedSessionTest"], check=True)


if __name__ == "__main__":
    main()
