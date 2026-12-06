# ODF Profile 來源

本文件記錄 OdfKit 內建 Profile 的來源、權威層級與驗證狀態。這份文件描述程式碼目前採用的 Profile 中繼資料，不代表外部政策來源的即時狀態。

## 狀態欄位

- `AuthorityLevel`：規則的權威層級。`Normative` 表示可直接追溯到規格或法規；`Compatibility` 表示用於互通或工具相容性；`Draft` 表示仍等待有效官方來源確認。
- `VerificationStatus`：來源確認程度。`VerifiedOfficial` 表示來源明確且直接；`OfficialButIndirect` 表示有官方來源但此 profile 是 OdfKit 的相容性映射；`CompatibilityOnly` 表示僅作工具相容性檢查；`NeedsActiveSource` 表示需要重新確認有效來源。
- `SupportedVersions`：Profile 接受的 ODF 版本範圍。

## 內建 Profile

| Profile | 來源 | 來源日期 | AuthorityLevel | VerificationStatus | SupportedVersions | 備註 |
|---|---|---:|---|---|---|---|
| `OASIS_ODF_1_0` | `https://docs.oasis-open.org/office/v1.0/OpenDocument-v1.0-os.pdf` | `2005-05-01` | `Normative` | `VerifiedOfficial` | `1.0` | 官方 OASIS ODF 1.0 標準。 |
| `OASIS_ODF_1_1` | `https://docs.oasis-open.org/office/v1.1/OS/OpenDocument-schema-v1.1.rng` | `2007-02-01` | `Normative` | `VerifiedOfficial` | `1.1` | 官方 OASIS ODF 1.1 標準。 |
| `OASIS_ODF_1_2` | `https://docs.oasis-open.org/office/v1.2/os/OpenDocument-v1.2-os-part1.html` | `2011-09-29` | `Normative` | `VerifiedOfficial` | `1.2` | 官方 OASIS ODF 1.2 標準。 |
| `OASIS_ODF_1_2_Strict` | `https://docs.oasis-open.org/office/v1.2/os/OpenDocument-v1.2-os-part1.html` | `2011-09-29` | `Normative` | `VerifiedOfficial` | `1.2` | 官方 OASIS ODF 1.2 嚴格一致性規範。 |
| `OASIS_ODF_1_2_Extended` | `https://docs.oasis-open.org/office/v1.2/os/OpenDocument-v1.2-os-part1.html` | `2011-09-29` | `Normative` | `VerifiedOfficial` | `1.2` | 官方 OASIS ODF 1.2 擴充一致性規範。 |
| `OASIS_ODF_1_3` | `https://docs.oasis-open.org/office/OpenDocument/v1.3/os/schemas/OpenDocument-v1.3-schema.rng` | `2021-04-27` | `Normative` | `VerifiedOfficial` | `1.3` | 官方 OASIS ODF 1.3 標準。 |
| `OASIS_ODF_1_3_Strict` | `https://docs.oasis-open.org/office/OpenDocument/v1.3/os/` | `2021-04-27` | `Normative` | `VerifiedOfficial` | `1.3` | 官方 OASIS ODF 1.3 嚴格一致性規範。 |
| `OASIS_ODF_1_3_Extended` | `https://docs.oasis-open.org/office/OpenDocument/v1.3/os/` | `2021-04-27` | `Normative` | `VerifiedOfficial` | `1.3` | 官方 OASIS ODF 1.3 擴充一致性規範。 |
| `OASIS_ODF_1_4_Strict` | `https://docs.oasis-open.org/office/OpenDocument/v1.4/os/` | `2025-10-06` | `Normative` | `VerifiedOfficial` | `1.4` | 官方 OASIS ODF 1.4 嚴格標準；OASIS Standard 文件日期為 2025-10-06，見 [odf14-gap-audit.md](odf14-gap-audit.md)。 |
| `OASIS_ODF_1_4_Extended` | `https://docs.oasis-open.org/office/OpenDocument/v1.4/os/` | `2025-10-06` | `Normative` | `VerifiedOfficial` | `1.4` | 官方 OASIS ODF 1.4 擴充標準；OASIS Standard 文件日期為 2025-10-06，見 [odf14-gap-audit.md](odf14-gap-audit.md)。 |
| `ISO_IEC_26300_2006` | `https://www.iso.org/standard/43485.html` | `2006-11-30` | `Normative` | `VerifiedOfficial` | `1.0` | ISO/IEC 26300:2006 標準（對應 ODF 1.0）。 |
| `ISO_IEC_26300_2015` | `https://www.iso.org/standard/66363.html` | `2015` | `Normative` | `VerifiedOfficial` | `1.2` | ISO/IEC 26300:2015 標準（對應 ODF 1.2 基準）。 |
| `ISO_IEC_26300_2025` | `https://www.iso.org/standard/88137.html` | `null` | `Draft` | `NeedsActiveSource` | `1.3` | ISO/IEC 26300-3（ODF 1.3）第 2 版，ISO 頁面顯示狀態為 International Standard under publication [60.00]，預計 2026-12 發布，尚未正式發布；原引用的 `standard/81404` 實為塗料標準 ISO 17463:2022，連結錯誤。profile 識別碼為公開 API，暫維持不變。 |
| `EU_InteroperableEurope` | `https://eur-lex.europa.eu/eli/reg/2024/903/oj` | `2024-03-13` | `Compatibility` | `OfficialButIndirect` | `all-known` | 歐盟公共部門互通性規範映射；來源為一般互通性法規，不是 ODF 專屬 profile。 |
| `EU_OfficeDocumentExchange` | `https://eur-lex.europa.eu/eli/reg/2024/903/oj` | `2024-03-13` | `Compatibility` | `OfficialButIndirect` | `all-known` | 歐盟可編輯辦公室文件交換相容性規範。 |
| `ROC_Taiwan_ODF_CNS15251` | `https://www.cnsonline.com.tw/?node=detail&generalno=15251-1&classno=X5018` | `2019-09-05` | `Normative` | `VerifiedOfficial` | `1.2` | 中華民國（臺灣）CNS 15251 ODF 1.2 國家標準；主來源為第 1 部綱要，並包含 [第 2 部 OpenFormula](https://www.cnsonline.com.tw/?node=detail&generalno=15251-2&classno=X5018) 與[第 3 部套件](https://www.cnsonline.com.tw/?node=detail&generalno=15251-3&classno=X5018)。三部分皆於 2019-09-05 修訂、2025-03-10 確認；原 CNS 15251 已廢止。 |
| `ROC_Taiwan_GovernmentODFTools` | `https://moda.gov.tw/digital-affairs/digital-service/app-services/248` | `null` | `Compatibility` | `CompatibilityOnly` | `all-known` | 中華民國 (臺灣) 政府 ODF 文件應用工具相容性規範。 |
| `DE_Government_ODF` | `https://www.it-planungsrat.de/fileadmin/beschluesse/2026/Beschluss_2026_03_Deutschland-Stack_Standards.pdf` | `2026` | `Normative` | `VerifiedOfficial` | `all-known` | Deutschland-Stack 標準附件直接列出 ODF，但未限定 ODF 版本；本 Profile 因此不宣稱特定版本。 |
| `FR_Government_ODF_RGI` | `https://www.numerique.gouv.fr/offre-accompagnement/reference-interoperabilite-rgi/` | `2016-04-22` | `Compatibility` | `VerifiedOfficial` | `1.2` | RGI v2.0（2016-04-20 arrêté，JORF 2016-04-22 公告，DINUM 頁面標示 en vigueur）將 ODF 標為「Recommandé」，對應 ODF 1.2／ISO/IEC 26300:2015 三部；僅為建議，非強制，故權威層級為 `Compatibility`。 |
| `NO_Government_ODF` | `https://lovdata.no/dokument/SF/forskrift/2013-04-05-959` | `2013-04-05` | `Normative` | `VerifiedOfficial` | `all-known` | FOR-2013-04-05-959（最後修訂 2021-10-08）§5 規定機關必須能接收 ODF 與 OOXML 等常見格式；條文未限定版本，也不強制產出 ODF。取代已廢止的 2009-09-25-1222。 |
| `BR_Government_ODF_ePING` | `https://www.gov.br/governodigital/pt-br/infraestrutura-nacional-de-dados/ePING_v2018_20171205.pdf` | `2018` | `Normative` | `VerifiedOfficial` | `1.2` | ePING 2018 版將 ODF 1.2（.odt／.ods／.odp）列為「Adotado」，對 SISP 聯邦機關具拘束力（Portaria 92/2014，經 Portaria 41/2019 更新）。狀態說明取自 PDF 圖例，未另核對葡文法條原文。 |
| `US_NARA_ODF` | `https://www.archives.gov/records-mgmt/policy/transfer-guidance-tables.html` | `null` | `Compatibility` | `OfficialButIndirect` | `all-known` | 美國 NARA 電子檔案移轉格式接受規則映射，不是完整 ODF 規格 profile。 |
| `NATO_ODF` | `https://nhqc3s.hq.nato.int/apps/nisp/NISP_Catalogue_02_APR_2026.pdf` | `2026-04-02` | `Normative` | `VerifiedOfficial` | `1.2-1.3` | NISP Version 17（2026-04-02）：ISO/IEC 26300-1～26300-3:2015（對應 ODF 1.2）於 [PFL-00269]／[PFL-00355]／[PFL-00592]／[PFL-00765] 列為 Mandatory；[PFL-00765] "Document File Formats (DM)" 同時將 OASIS OpenDocument V1.3 (2021) 列為 Mandatory，屬本次複查新發現的版本擴展，非單純來源更新。原引用的 `NISP-Vol3-v15-release.pdf` 路徑已失效（改為整合式目錄 PDF）。 |
| `PT_Government_ODF_RNID` | `https://files.dre.pt/1s/2018/01/00400/0012100127.pdf` | `2018-01-05` | `Normative` | `VerifiedOfficial` | `1.2` | 葡萄牙 RNID 表 II 將 ODF 1.2 列為可編輯文件的強制規格。 |
| `BE_Government_ODF` | `https://bosa.belgium.be/` | `null` | `Draft` | `NeedsActiveSource` | `all-known` | 比利時 BOSA 來源入口；ODF 義務源自 2006-06-23 部長會議決議與 2007 年聯邦備忘錄，但 BOSA 站內查無直接列出 ODF 的現行條目（`dt.bosa.be` 的開放標準頁目前不可達），仍需確認有效官方條目。 |
| `IT_Government_ODF_CAD` | `https://www.agid.gov.it/sites/agid/files/2024-06/allegato_2_formati_di_file_e_riversamento.pdf` | `2024-06` | `Compatibility` | `VerifiedOfficial` | `1.2` | AgID 文件管理指引 Allegato 2（2024-06）列出 OpenDocument（ISO/IEC 26300-1/3:2015、OASIS ODF 1.2），並建議可編輯文件使用 .odt；屬建議而非強制。 |
| `UK_Government_ODF_1_2` | `https://www.gov.uk/government/publications/open-standards-for-government/sharing-or-collaborating-with-government-documents` | `2026-01-29` | `Normative` | `VerifiedOfficial` | `1.2` | 英國政府 ODF 1.2 相容性規範；官方頁面於 2026-01-29 更新後仍明定使用 ODF 1.2。 |
| `NL_Government_ODF` | `https://www.forumstandaardisatie.nl/open-standaarden/odf` | `null` | `Normative` | `VerifiedOfficial` | `1.2` | 荷蘭政府 ODF 1.2 相容性規範。 |
| `SK_Government_ODF` | `https://www.slov-lex.sk/pravne-predpisy/SK/ZZ/2020/78/` | `2020-04-16` | `Normative` | `VerifiedOfficial` | `1.2` | Vyhláška č. 78/2020 Z. z. §19 ods. 1 písm. b) bod 1：直接讀取官方法規原文，確認條文寫「Open Document Format (.odt) najviac vo verzii 1.2 podľa... (OASIS)」（.odt 檔案最高至 1.2 版）。來源網址已由入口頁改指法規原文本身。 |
| `DK_Government_ODF` | `https://digst.dk/it-loesninger/standarder/` | `null` | `Draft` | `NeedsActiveSource` | `1.2` | 本次未找到現行且直接限定 ODF 1.2 的官方規範條目，故降級等待有效來源。 |
| `MY_Government_ODF` | `https://www.digital.gov.my/` | `null` | `Draft` | `NeedsActiveSource` | `1.2` | 馬來西亞數位政府來源入口；仍需確認目前有效且直接列出 ODF 的官方條目。 |
| `KR_Government_ODF` | `https://www.mois.go.kr/` | `null` | `Draft` | `NeedsActiveSource` | `1.2` | 本次未找到 MOIS 直接且現行的 KS X ISO/IEC 26300 規範條目，故不得維持已驗證狀態。 |
| `ZA_Government_ODF` | `https://www.dpsa.gov.za/` | `null` | `Draft` | `NeedsActiveSource` | `all-known` | 可找到 2007 年採用 ODF 的歷史證據，但本次未找到現行官方規範與版本邊界，故降級等待有效來源。 |

## 維護規則

- 若 Profile 的 `SourceUrl`、`SourceDate`、`AuthorityLevel`、`VerificationStatus` 或 `SupportedVersions` 變更，必須同步更新本文件與相關測試。
- `NeedsActiveSource` 的 Profile 不得在文件中標示為 official、verified 或 normative。
- `CompatibilityOnly` 的 Profile 不得用於宣稱法規合規，只能描述為工具或流程相容性檢查。
- `all-known` 表示目前程式碼接受所有已建模的 ODF 版本，不代表外部來源明確批准所有版本。

## 2026-08-02 Profile 增刪稽核

- **不新增 Profile**：本次找到的最新官方更新（例如英國於 2026-01-29 更新 ODF 1.2 指引、德國
  2026 Deutschland-Stack 納入 ODF）都屬既有國家／組織 Profile 的來源更新，沒有形成新的
  ODF 技術一致性邊界。
- **不刪除公開成員**：既有 `ItGovernmentOdf`、`DkGovernmentOdf`、`KrGovernmentOdf` 與
  `ZaGovernmentOdf` 仍代表已知政策脈絡，但缺少可直接驗證的現行 ODF 規範。為保留呼叫端相容性，
  本次將其降為 `Draft`／`NeedsActiveSource`，而非讓程式繼續宣稱已驗證或直接移除公開 API。
- **來源更新而非新增**：CNS 15251 改指現行的 15251-1～15251-3；德國、NATO、葡萄牙及
  斯洛伐克改用直接官方來源，並收斂其實際版本邊界。
- **不以泛稱建立 Profile**：僅提到 ODF、只連到機關首頁、產品支援矩陣或非現行歷史採用證據，
  均不足以新增 `VerifiedOfficial` Profile。

## 2026-09-13 全量複查

- **ODF 核心規格版本**：確認 OASIS 目前最新標準仍為 ODF 1.4（正式文本時間戳記
  2025-10-06），沒有 1.5 或更新草案在進行；本文件與 [odf14-gap-audit.md](odf14-gap-audit.md)
  的追蹤維持不變。
- **降級**：`NO_Government_ODF` 原引用的 2009 年挪威法規已於 2013 年被廢止（Lovdata
  標註 Opphevet），且該法規原文規定版本為 ODF **1.1**，並非先前誤植的 1.2；已降為
  `Draft`／`NeedsActiveSource`，版本欄同步更正。
- **維持現狀（逐一複查，未發現新來源）**：`FrGovernmentOdfRgi`、`BeGovernmentOdf`、
  `BrGovernmentOdfEPing`、`ItGovernmentOdfCad`、`DkGovernmentOdf`、`MyGovernmentOdf`、
  `KrGovernmentOdf`、`ZaGovernmentOdf` 逐一重新查證官方入口頁，均未找到可直接驗證、
  現行有效的 ODF 版本條文，維持既有 `Draft`／`NeedsActiveSource` 狀態。
- **重新確認為現行有效**：`OASIS_ODF_1_4_*`、`EU_*`、
  `ROC_Taiwan_ODF_CNS15251`（2025-03-10 五年重新確認）、`ROC_Taiwan_GovernmentODFTools`、
  `DE_Government_ODF`（直接讀取官方 PDF 原文確認列出 ODF）、`US_NARA_ODF`（頁面審查日期
  2026-03-11）、`PT_Government_ODF_RNID`（直接讀取官方公報原文確認 TABELA II 列
  「ODF 1.2 Obrigatório」）、`UK_Government_ODF_1_2`（頁面更新日 2026-01-29）、
  `NL_Government_ODF`（ODF 1.2 仍為強制下限，官方頁面另建議轉往 1.3）。
- **後續追蹤已解決**：`NATO_ODF` 原引用 PDF 路徑確認是文件搬遷，不是服務中斷——NATO
  NHQC3S 入口網站（`nhqc3s.hq.nato.int`）本身可正常連上，NISP 已改用整合式目錄
  PDF（`apps/nisp/NISP_Catalogue_02_APR_2026.pdf`，NISP Version 17）。直接下載並以
  `pdftotext` 轉出全文檢索確認：ISO/IEC 26300 三部（ODF 1.2）仍在多個 FMN Spiral
  profile 與 [PFL-00765] "Document File Formats (DM)" 列為 Mandatory，且 [PFL-00765]
  同時新增將 OASIS OpenDocument V1.3 (2021) 列為 Mandatory，故 `SupportedVersions`
  由 `1.2` 擴大為 `1.2, 1.3`。`SK_Government_ODF` 也已取得完整法規文件（Vyhláška
  č. 78/2020 Z. z.）確認：§19 ods. 1 písm. b) bod 1 原文寫「Open Document Format
  (.odt) najviac vo verzii 1.2」，與既有引用一致，來源改指法規原文本身。
- **新國家候選（尚未新增，僅記錄待辦）**：交叉比對英文維基百科 OpenDocument 條目
  Adoption 段落，找到本文件目前未收錄、且非本次既有草稿項目重複的候選名單：阿根廷、
  克羅埃西亞、芬蘭、匈牙利、印度、日本、拉脫維亞、波蘭、俄羅斯、塞爾維亞、瑞士、
  土耳其、烏拉圭、委內瑞拉，以及次國家層級的香港、美國麻州等。抽查瑞士 eCH-0014
  發現：官方頁面摘要無法確認是否列出 ODF，需下載完整 PDF 逐條核對——這代表每個候選
  國家都需要類似本文件其他項目的一手來源查證工作量，維基百科條目本身不足以構成
  `VerifiedOfficial` 或甚至 `Draft` 來源。在個別完成官方來源查證前，不新增這些國家。

## 2026-11-15 剩餘缺來源 Profile 複查

- **升級**：`FR_Government_ODF_RGI`、`IT_Government_ODF_CAD`、`BR_Government_ODF_ePING`、`NO_Government_ODF` 已找到現行一手來源並改為 `VerifiedOfficial`。法、義僅為建議（`Compatibility`）；巴西對聯邦機關具拘束力；挪威只要求「能接收」，版本範圍因此為 `all-known`。
- **維持 `Draft`／`NeedsActiveSource`**：`BE`（僅有 2006 年部長會議決議的二手報導）、`DK`（2011 年專家委員會建議不列入強制清單）、`MY`（2007/08 年採用，現行狀態不明）、`KR`（KS X ISO/IEC 26300 存在，但無公務強制規定）、`ZA`（PSR 2016 第 97 條要求遵守 MIOS，但 MIOS 5.0 本文無法取得一手確認）。

## 2026-11-14 ISO 來源更正

- `ISO_IEC_26300_2025`：以瀏覽器逐頁核對，`https://www.iso.org/standard/81404.html` 是 ISO 17463:2022（塗料），並非 ODF。ISO 的 ODF 1.3 版本為 ISO/IEC 26300-3 第 2 版（`standard/88137`），仍在出版程序，故降為 `Draft`／`NeedsActiveSource`，來源日期改為空值；正式發布後再確認並升級。

## 2026-12-06 ISO 26300-3 複查

- `ISO_IEC_26300_2025`：於 ISO 目錄複查 ISO/IEC 26300-3 第 2 版（`standard/88137`，ODF 1.3），仍未確認為已正式發布之 International Standard，依維護規則維持 `Draft`／`NeedsActiveSource`。
