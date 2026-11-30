# LLM provider catalog: key checks, balances, errors, fix URLs (M.VALT-T200)

Research for Vault's key-and-credit dashboard, 2026-11-30. Ranking source: [Artificial Analysis Intelligence
Index](https://artificialanalysis.ai/leaderboards/models) (fetched 2026-11-30; creator order matches the owner's list),
corroborated by [Arena](https://arena.ai/leaderboard/text) (Nov 22, 2026). **(U) = unverified from official docs:
confirm each with a live call before relying on it.** B = `Authorization: Bearer <key>`.

## Tier 1: the top 10 labs (Artificial Analysis order)

| # | id | Base URL / auth | Key check | Balance endpoint | Errors that tell problems apart | Keys / billing |
|---|---|---|---|---|---|---|
| 1 | claude | `https://api.anthropic.com`; `x-api-key` (or B) + `anthropic-version` | `GET /v1/models` | none | 401 `authentication_error` (key invalid); 402 `billing_error` (no credits); 403 `permission_error`; 429 `rate_limit_error`; 429 with `error.details.error_code: enforced_spend_limit_reached` = spend cap (no `retry-after`); 400 = user-set spend limit | [keys](https://platform.claude.com/settings/keys); billing (U) |
| 2 | openai | `https://api.openai.com/v1`; B | `GET /v1/models` | none | 401 invalid key / wrong org / IP; 429 `error.code` `credit_balance_exhausted` (no credits) or `organization_spend_limit_exceeded`; else rate limit (`Retry-After`) | platform.openai.com/api-keys (U); billing (U) |
| 3 | gemini | `https://generativelanguage.googleapis.com/v1beta/openai/`; B (native: `x-goog-api-key`) | `GET .../openai/models` | none | 400 `INVALID_ARGUMENT` / `API_KEY_INVALID` (key invalid, seen live); 403 `PERMISSION_DENIED` (leaked key, unpaid billing, verification); 402 depleted prepay; 429 `RESOURCE_EXHAUSTED` | aistudio.google.com/apikey (U) |
| 4 | meta | `https://api.meta.ai/v1`; B | `GET /v1/models` (U) | (U) | (U) | [Meta Model API](https://dev.meta.ai/products/meta-model-api/); access may be US-only preview (press reports) |
| 5 | kimi | `https://api.moonshot.ai/v1`; B | `GET /v1/models` | `GET /v1/users/me/balance`: `data.available_balance` (<= 0 blocks calls), `data.cash_balance` (may be negative) | 401 also when a `.ai` platform key is used on `.com` or the reverse | [keys](https://platform.kimi.ai/console/api-keys) |
| 6 | qwen | `https://dashscope-intl.aliyuncs.com` (workspace domain preferred); B (U) | models list (U) | none | 401 `InvalidApiKey` (also wrong-region key: show a region hint); 403 `Arrearage` (overdue); 429 `Throttling.RateQuota` (rate); 429 `Throttling.AllocationQuota` / `insufficient_quota` (quota gone) | (U) |
| 7 | step | `https://api.stepfun.ai/v1` (global) or `https://api.stepfun.com/v1` (China); B | `GET /v1/models` (U) | (U) | keys work only on their own domain (U) | platform.stepfun.ai (U) |
| 8 | grok | `https://api.x.ai/v1`; B | `GET /v1/models` | `GET https://management-api.x.ai/v1/billing/teams/{team_id}/prepaid/balance` with a **management key**; `total.val` = USD cents | 400 wrong key; 401 missing header; 403 blocked; 429 | console.x.ai (U) |
| 9 | hunyuan | `https://tokenhub-intl.tencentcloudmaas.com/v1`; B | `GET /v1/models` | none | 401002 = key and base URL from different regions (Guangzhou vs Singapore); [error codes](https://www.tencentcloud.com/document/product/1300/82348) | [keys](https://console.tencentcloud.com/tokenhub/apikey); [billing](https://www.tencentcloud.com/document/product/1300/78936) |
| 10 | deepseek | `https://api.deepseek.com`; B | `GET /user/balance` (doubles as the check) | `GET /user/balance`: `is_available`, `balance_infos[].total_balance`, `currency` | 401 key invalid; 402 insufficient balance; 429 | platform.deepseek.com/api_keys (U); top-up (U) |

## Tier 2

| id | Base URL / auth | Key check | Balance | Errors | Keys / billing |
|---|---|---|---|---|---|
| glm (Z AI) | `https://api.z.ai/api/paas/v4`; B | (U) | none | (U) | (U) |
| baidu | `https://qianfan.baidubce.com/v2`; B (secondary sources) | (U) | (U) | (U) | (U); also on OpenRouter |
| mimo (Xiaomi) | `https://api.xiaomimimo.com/v1`; `api-key` or B | (U) | (U) | (U) | platform.xiaomimimo.com; Token Plan `tp-` keys are separate from pay-as-you-go |
| minimax | `api.minimax.io` (U) | (U) | (U) | (U) | [keys](https://platform.minimax.io/user-center/basic-information/interface-key) |
| mistral | `https://api.mistral.ai`; B | `GET /v1/models` | none | (U) | console.mistral.ai (U) |
| cohere | `https://api.cohere.com`; B | `POST /v1/check-api-key` returns `{valid}` | none | 401 invalid; 402 billing limit; 429 (trial rate limit) | dashboard.cohere.com (U) |
| perplexity | `https://api.perplexity.ai`; B | no token-free check known | none | (U) | console.perplexity.ai; [billing](https://console.perplexity.ai/project/billing) |
| openrouter | `https://openrouter.ai/api/v1`; B | `GET /api/v1/key` | same: `data.limit_remaining`, `usage` | 401 incl. "User not found" (account gone, seen live); 402 `metadata.limit_source` = `openrouter_credits` / `openrouter_key_limit` / `openrouter_in_flight_budget`; 429 `rate_limit_exceeded` | openrouter.ai/settings/keys (U) |
| together | `https://api.together.xyz/v1`; B | `GET /v1/models` | none | 401; 402 no credits; 403; 429 | (U) |
| groq | `https://api.groq.com/openai/v1`; B | `GET /models` | none | 401, 403, 429 | console.groq.com/keys (U) |
| cerebras | `https://api.cerebras.ai/v1` (U) | (U) | none | 401, 404, 429 | (U) |
| fireworks | (U); B | (U) | none (quota API exists) | (U) | dashboard or `firectl api-key create` |

Not researched yet: Thinking Machines, InclusionAI, Joy Future Academy, NVIDIA, ByteDance (BytePlus ModelArk).

## Design notes
- **One generic probe covers most:** `GET {base}/models` with B for openai, mistral, groq, kimi, gemini (`/openai/` base),
  openrouter, meta, hunyuan, step, together, cerebras, fireworks, grok. Overrides: claude (headers), cohere
  (`POST /v1/check-api-key`), deepseek (`/user/balance`), perplexity (no free check; mark "not checkable").
- **Real balances with the inference key:** deepseek, kimi, openrouter. xAI needs a management key and team ID stored
  beside the inference key. Everyone else: credits are inferred from error codes (402s, OpenAI's
  `credit_balance_exhausted`, Anthropic's `billing_error` / spend cap).
- **Classify** by HTTP status plus the provider's code: invalid or revoked key, account gone, out of credits, spend cap,
  rate limited, wrong region or platform, blocked or permission. Each verdict carries the fix URL.
- **Live results 2026-11-30:** claude 401, openai 401, gemini 400 key invalid, groq 401, openrouter 401 "User not
  found", deepseek valid but balance -0.01 USD; mistral, cohere, xai, together, fireworks OK; no kimi key stored.
