# Security policy

Please report security issues through GitHub's private vulnerability reporting for this repository, if enabled. If it is not enabled, open an issue asking the maintainer to enable private reporting; do not include exploit details or private files in a public issue.

Tiny's optional updater downloads only the `TinySetup.exe` asset from the latest public GitHub release and checks the SHA-256 digest returned by GitHub before launching it. Do not publish a release without the installer asset and its digest.
