# 相依套件、Actions 與 CI 失敗處理

適用於：修改 `Directory.Packages.props`、`.github/workflows/*`、相依政策檔，或修復 CI 失敗時。

## 為什麼需要整批處理

版本與 SHA 同時被多處鎖定，且各閘門在 CI 中依序執行；只修眼前失敗的那一步，
下一步會接著失敗，每次都要等一輪 CI。因此一次性盤點、一次性修正。

## 同步清單

升級相依套件或 Action 時，下列位置必須同一次 commit 一起更新：

| 變更 | 必須同步 |
| --- | --- |
| `Directory.Packages.props` 的版本 | `eng/webfont-dependency-policy.json`（含 `Microsoft.NET.ILLink.Tasks`，其版本隨 CI 的 SDK）、`eng/webfont-standards-dependency-policy.json` |
| `github/codeql-action` 等 Action 的 SHA | 所有 workflow 中同一 Action 的 pin（`codeql.yml`、`scorecard.yml` 等）與版本註解；以 `grep -rn "<action 名稱>" .github` 找全 |
| NuGet 安全公告（NU1903，警告視為錯誤） | 受影響套件與其傳遞相依；先查公告的 `first_patched_version` |

## 修復 CI 失敗的流程

1. 讀失敗日誌找出根因，再列出同一根因可能牽動的所有閘門，不要只修第一個錯誤。
2. 先在本機執行下列腳本（至少能跑的全跑），再推送：
   - `dotnet restore OdfKit.slnx`
   - `pwsh eng/Test-WebFontStandardsAndDependencies.ps1`
   - `pwsh eng/Test-GitHubActionsPolicy.ps1 -Online`（可選；「是否最新版」只由每週 `dependency-freshness` 稽核，不阻擋 push）
   - `pwsh eng/Test-WebFontSupplyChain.ps1`
   - `pwsh eng/Test-NuGetPack.ps1`
3. 本機無法重現的項目（例如 CI 的 SDK 與本機不同）要在回報中明說，不要宣稱已驗證。
4. 推送後逐一檢查該 commit 的全部工作流程，不以單一綠燈代表全綠。
5. 只有失敗原因確認為暫時性（外部服務、網路）時才重跑失敗工作；重跑前先確認沒有可修的根因。
