# Implementation decisions

- Use Docker Desktop for the local PostgreSQL service. The .NET 10 SDK can be used from an isolated tool directory for development and is supplied by the container build for evaluator startup.
- Use Codex for S01. The selected session model and available allowance are not exposed in the workspace.
