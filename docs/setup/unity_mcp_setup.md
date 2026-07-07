# Unity MCP Setup (Codex + Unity 2022.3)

This project is pinned to Unity `2022.3.43f1`, so MCP integration uses:

- `CoplayDev/unity-mcp` (Unity 2021.3+ compatible)

## What Has Already Been Configured

1. Unity package dependency was added:
- `unity/Hand Tracking/Packages/manifest.json`
  - `com.coplaydev.unity-mcp` -> `https://github.com/CoplayDev/unity-mcp.git?path=/MCPForUnity#main`

2. Codex MCP server entry was added:
- `~/.codex/config.toml`

```toml
[mcp_servers.unityMCP]
command = "uvx"
args = ["--from", "mcpforunityserver", "mcp-for-unity", "--transport", "stdio"]
```

## Remaining Manual Steps (Mac)

1. Accept Xcode license (required by Homebrew on this machine):

```bash
sudo xcodebuild -license accept
```

2. Install `uv`:

```bash
brew install uv
```

3. Verify runtime:

```bash
uvx --version
```

4. Restart Codex app/session so MCP config reloads.

## Unity-Side Enablement

1. Open project in Unity and let Package Manager resolve dependencies.
2. Confirm package exists in Package Manager:
- `com.coplaydev.unity-mcp`
3. Open MCP panel:
- `Window > MCP for Unity`
4. Start/enable the Unity MCP server from that panel.

## Quick Validation

After completing steps above:

1. In Codex, list available MCP tools (or invoke a simple Unity scene query).
2. In Unity, confirm incoming MCP requests appear in the MCP panel/log.

If Codex cannot connect, re-check:
- `~/.codex/config.toml` syntax
- `uvx` availability on PATH
- Unity package import completed successfully
