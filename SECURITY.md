# Security Policy

## Local-Only Privacy
Project Exporter runs **100% locally** on your Windows machine. It makes **no network or telemetry calls** and never transmits your source code anywhere.

## Secrets Protection Disclaimer
The built-in Secrets Detector (filename checks and regex content scanning/redaction) is **best-effort** and cannot guarantee detection of every secret, custom credential format, or obfuscated token. Always review exported files — especially before uploading them to external AI chat apps or third-party tools.

## Reporting a Security Issue
Please do **not** open a public GitHub issue for security vulnerabilities. Instead, report it privately via GitHub Security Advisories at [Abdulrhman774/ProjectExporter/security](https://github.com/Abdulrhman774/ProjectExporter/security) or directly to the **ByteCore** maintainers. Include steps to reproduce and the affected version (`About` dialog or `<Version>` in `ProjectExporter.csproj`).
