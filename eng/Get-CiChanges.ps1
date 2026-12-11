#Requires -Version 7.0
<#
.SYNOPSIS
依兩個 commit 之間的變更檔案，判斷主 CI 需要跑哪些層級，並寫入 GITHUB_OUTPUT。

.DESCRIPTION
GitHub 的路徑過濾是 workflow 層級；整個 workflow 被跳過時，其必要檢查會停在 Pending。
本腳本改在 job 層級判斷（job 被 if 跳過時回報成功），讓純文件變更只跑輕量靜態閘門，
WebFont 驗證只在相關路徑變動時執行。判斷不確定時一律保守地全部執行。

輸出：
- code：非純文件變更（需要建置與測試）
- webfont：WebFont、共用建置設定或本 workflow 本身變動
#>
[CmdletBinding()]
param(
    [string]$Base = "",
    [string]$Head = "HEAD",
    [string]$EventName = $env:GITHUB_EVENT_NAME
)

$ErrorActionPreference = "Stop"

function Set-CiOutput([bool]$Code, [bool]$WebFont, [string]$Reason) {
    $codeText = $Code.ToString().ToLowerInvariant()
    $webFontText = $WebFont.ToString().ToLowerInvariant()
    Write-Host "code=$codeText webfont=$webFontText（$Reason）"
    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_OUTPUT)) {
        "code=$codeText" | Out-File -LiteralPath $env:GITHUB_OUTPUT -Append -Encoding utf8
        "webfont=$webFontText" | Out-File -LiteralPath $env:GITHUB_OUTPUT -Append -Encoding utf8
    }
}

if ($EventName -eq "workflow_dispatch") {
    Set-CiOutput $true $true "手動觸發，全部執行"
    return
}

if ([string]::IsNullOrWhiteSpace($Base) -or $Base -match '^0+$') {
    Set-CiOutput $true $true "沒有可比較的基準，全部執行"
    return
}

# 淺層 checkout 不含基準 commit；只取該單一 commit，再以兩點 diff 比較樹狀內容。
& git fetch --no-tags --depth=1 origin $Base 2>&1 | Out-Null
$files = @(& git diff --name-only $Base $Head 2>$null)
if ($LASTEXITCODE -ne 0 -or $files.Count -eq 0) {
    Set-CiOutput $true $true "無法取得變更清單，全部執行"
    return
}

$docOnly = '^(.*\.md|docs/.*\.(png|jpe?g|gif|svg))$'
$webFontPaths = @(
    '^OdfKit\.WebFonts\.',
    '^tests/OdfKit\.WebFont',
    '^samples/WebFonts\.',
    '^eng/.*[Ww]eb[Ff]ont',
    '^Directory\.Packages\.props$',
    '^global\.json$',
    '^\.github/actions/',
    '^\.github/workflows/ci\.yml$',
    '^eng/Get-CiChanges\.ps1$'
)

$code = $false
$webFont = $false
foreach ($file in $files) {
    if ($file -match $docOnly) { continue }
    $code = $true
    foreach ($pattern in $webFontPaths) {
        if ($file -match $pattern) { $webFont = $true; break }
    }
}

Set-CiOutput $code $webFont "$($files.Count) 個檔案變更"
