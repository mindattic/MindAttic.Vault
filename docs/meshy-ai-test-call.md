# Meshy.Ai credential

Provider id `meshy-ai` (catalog entry in `ProviderCatalog.cs`), bucket `LLM`, type `bearer`.
Key page: https://www.meshy.ai/developers/keys

## Verified test call

```
curl -H "Authorization: Bearer $MESHY_API_KEY" https://api.meshy.ai/openapi/v1/balance
```

Response (2026-11-22):

```json
{"balance":1230,"monthly_credits":1030,"permanent_credits":200,"monthly_resets_at":1797972194000}
```

`200 OK` — key is valid and stored in Vault (`%APPDATA%\MindAttic\LLM\providers.json`).

## MCP server

Also registered as a user-scope Claude Code MCP server (`claude mcp add -s user meshy ...`),
wrapping `npx -y @meshy-ai/meshy-mcp-server`. Requires a Claude Code restart to pick up its tools
in an already-running session.
