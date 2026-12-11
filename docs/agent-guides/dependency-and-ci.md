# 相依套件、Actions 與 CI 失敗處理

適用於：修改 `Directory.Packages.props`、`.github/workflows/*`、相依政策檔，或修復 CI 失敗時。

## 為什麼需要整批處理

版本與 SHA 同時被多處鎖定，且各閘門在 CI 中依序執行；只修眼前失敗的那一步，
下一步會接著失敗，每次都要等一輪 CI。因此一次性盤點、一次性修正。

## 同步清單

政策檔只審核「主版」與「授權」，不要求每次 patch／minor 升級都同步（否則每個 Dependabot PR 都會
因政策檔過期而失敗）。需要同次 commit 一起更新的只有：

| 變更 | 必須同步 |
| --- | --- |
| 升級 WebFont 直接相依的**主版**，或新增／移除相依 | `eng/webfont-standards-dependency-policy.json` 的 `approvedMajor`、`eng/webfont-dependency-policy.json`（含授權宣告） |
| 新增解析出的傳遞相依 | `eng/webfont-dependency-policy.json`（未審核相依會失敗） |
| `github/codeql-action` 等 Action 的 SHA | 所有 workflow 中同一 Action 的 pin（`codeql.yml`、`scorecard.yml` 等）與版本註解；以 `grep -rn "<action 名稱>" .github` 找全 |
| NuGet 安全公告（NU1903，警告視為錯誤） | 受影響套件與其傳遞相依；先查公告的 `first_patched_version` |

同主版內的版本變動只會在 `Test-WebFontSupplyChain.ps1` 產生警告（授權仍會以實際版本重新核對）。
政策檔裡的 `version` 欄位視為「上次審核版本」，可在有空時批次更新。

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
