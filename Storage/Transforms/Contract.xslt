<?xml version="1.0" encoding="utf-8"?>
<xsl:stylesheet version="1.0"
                xmlns:xsl="http://www.w3.org/1999/XSL/Transform"
                xmlns:c="http://econtracthub.vn/schema/v1"
                xmlns:ds="http://www.w3.org/2000/09/xmldsig#"
                exclude-result-prefixes="c ds">

  <xsl:output method="html" encoding="utf-8" indent="yes" doctype-system="about:legacy-compat" />

  <!-- Tham số truyền vào từ XsltArgumentList -->
  <xsl:param name="IsTampered" select="'false'" />

  <xsl:template match="/c:Contract">
    <xsl:variable name="isTamperedFlag" select="string($IsTampered) = 'true'" />
    <xsl:variable name="sigCount" select="count(c:Signatures/ds:Signature)" />
    <xsl:variable name="sideASig" select="c:Signatures/ds:Signature[@Id='Signature-SideA' or ds:Object/c:SignerInfo/@Role='SideA'][1]" />
    <xsl:variable name="sideBSig" select="c:Signatures/ds:Signature[@Id='Signature-SideB' or ds:Object/c:SignerInfo/@Role='SideB'][1]" />
    <xsl:variable name="isFullySignedValid" select="not($isTamperedFlag) and $sigCount &gt;= 2" />

    <html lang="vi">
      <head>
        <meta charset="utf-8" />
        <meta name="viewport" content="width=device-width, initial-scale=1.0" />
        <title>
          <xsl:value-of select="c:Metadata/c:ContractId" /> - <xsl:value-of select="c:Metadata/c:Title" />
        </title>
        <style>
          * {
            box-sizing: border-box;
          }

          body {
            margin: 0;
            padding: 24px 16px 48px;
            background-color: #eef2f6;
            font-family: "Times New Roman", "Liberation Serif", Georgia, serif;
            color: #111827;
            line-height: 1.55;
          }

          /* Thanh công cụ trên màn hình (ẩn khi in) */
          .toolbar {
            max-width: 210mm;
            margin: 0 auto 18px;
            padding: 12px 18px;
            background: #0f172a;
            color: #f8fafc;
            border-radius: 10px;
            display: flex;
            align-items: center;
            justify-content: space-between;
            gap: 12px;
            font-family: "Segoe UI", system-ui, -apple-system, sans-serif;
            box-shadow: 0 8px 24px rgba(15, 23, 42, 0.16);
          }

          .toolbar-info {
            display: flex;
            align-items: center;
            gap: 10px;
            flex-wrap: wrap;
            font-size: 14px;
          }

          .toolbar-badge {
            background: #1e293b;
            border: 1px solid #334155;
            color: #93c5fd;
            padding: 3px 10px;
            border-radius: 999px;
            font-weight: 600;
            font-size: 12px;
          }

          .btn-print {
            background: #2563eb;
            color: #ffffff;
            border: none;
            padding: 9px 18px;
            border-radius: 8px;
            font-size: 14px;
            font-weight: 600;
            cursor: pointer;
            font-family: "Segoe UI", system-ui, -apple-system, sans-serif;
            transition: background 0.15s ease;
          }

          .btn-print:hover {
            background: #1d4ed8;
          }

          /* Banner cảnh báo giả mạo */
          .tamper-banner {
            max-width: 210mm;
            margin: 0 auto 18px;
            padding: 16px 20px;
            background: #fef2f2;
            border: 2px solid #dc2626;
            border-left: 8px solid #dc2626;
            border-radius: 8px;
            color: #991b1b;
            font-family: "Segoe UI", system-ui, -apple-system, sans-serif;
            box-shadow: 0 6px 18px rgba(220, 38, 38, 0.15);
          }

          .tamper-banner-title {
            font-size: 17px;
            font-weight: 800;
            letter-spacing: 0.4px;
            margin: 0 0 4px;
            text-transform: uppercase;
          }

          .tamper-banner-desc {
            margin: 0;
            font-size: 13.5px;
            color: #7f1d1d;
          }

          /* Tờ giấy chuẩn khổ A4 */
          .a4-page {
            position: relative;
            width: 210mm;
            min-height: 297mm;
            margin: 0 auto;
            padding: 20mm 20mm 22mm;
            background: #ffffff;
            box-shadow: 0 12px 32px rgba(15, 23, 42, 0.12);
            border-radius: 4px;
            overflow: hidden;
          }

          .tamper-watermark {
            position: absolute;
            top: 42%;
            left: 50%;
            transform: translate(-50%, -50%) rotate(-32deg);
            font-family: "Segoe UI", system-ui, sans-serif;
            font-size: 56px;
            font-weight: 900;
            color: rgba(220, 38, 38, 0.11);
            border: 8px solid rgba(220, 38, 38, 0.13);
            padding: 16px 32px;
            white-space: nowrap;
            pointer-events: none;
            z-index: 1;
          }

          .a4-content {
            position: relative;
            z-index: 2;
          }

          /* Quốc hiệu - Tiêu ngữ */
          .national-header {
            text-align: center;
            margin-bottom: 18px;
          }

          .national-name {
            font-size: 14px;
            font-weight: 700;
            letter-spacing: 0.5px;
            text-transform: uppercase;
            margin: 0;
          }

          .national-motto {
            font-size: 14px;
            font-weight: 700;
            margin: 3px 0 6px;
          }

          .motto-line {
            width: 170px;
            height: 1.5px;
            background: #111827;
            margin: 0 auto;
          }

          /* Tiêu đề hợp đồng */
          .contract-heading {
            text-align: center;
            margin: 22px 0 18px;
          }

          .contract-title {
            font-size: 21px;
            font-weight: 700;
            text-transform: uppercase;
            margin: 0 0 6px;
            color: #0f172a;
          }

          .contract-meta-sub {
            font-size: 13.5px;
            color: #374151;
            margin: 2px 0;
          }

          /* Hộp tóm tắt thông tin và giá trị */
          .summary-box {
            display: table;
            width: 100%;
            border: 1px solid #cbd5e1;
            background: #f8fafc;
            border-radius: 6px;
            margin: 16px 0 20px;
            border-collapse: collapse;
          }

          .summary-row {
            display: table-row;
          }

          .summary-cell {
            display: table-cell;
            width: 25%;
            padding: 10px 12px;
            border-right: 1px solid #e2e8f0;
            vertical-align: top;
          }

          .summary-cell:last-child {
            border-right: none;
          }

          .summary-label {
            font-family: "Segoe UI", system-ui, sans-serif;
            font-size: 11px;
            font-weight: 600;
            text-transform: uppercase;
            color: #64748b;
            margin-bottom: 4px;
          }

          .summary-value {
            font-size: 14px;
            font-weight: 700;
            color: #0f172a;
          }

          .summary-value.money {
            color: #1d4ed8;
            font-size: 15px;
          }

          /* Tiêu đề mục */
          .section-heading {
            font-size: 14.5px;
            font-weight: 700;
            text-transform: uppercase;
            color: #0f172a;
            border-bottom: 1.5px solid #1e293b;
            padding-bottom: 4px;
            margin: 20px 0 12px;
          }

          /* Thông tin 2 bên */
          .parties-grid {
            width: 100%;
            border-collapse: separate;
            border-spacing: 0 10px;
          }

          .party-card {
            border: 1px solid #cbd5e1;
            border-radius: 6px;
            padding: 12px 14px;
            margin-bottom: 12px;
            background: #ffffff;
          }

          .party-card-title {
            font-size: 14px;
            font-weight: 700;
            color: #1e3a8a;
            margin: 0 0 8px;
            text-transform: uppercase;
          }

          .party-table {
            width: 100%;
            border-collapse: collapse;
            font-size: 13.5px;
          }

          .party-table td {
            padding: 3px 6px 3px 0;
            vertical-align: top;
          }

          .party-table td.label {
            width: 145px;
            font-weight: 700;
            color: #374151;
          }

          /* Bảng điều khoản */
          .clauses-table {
            width: 100%;
            border-collapse: collapse;
            margin-top: 8px;
            font-size: 13.5px;
          }

          .clauses-table th {
            background: #f1f5f9;
            color: #0f172a;
            font-weight: 700;
            text-align: left;
            padding: 9px 10px;
            border: 1px solid #cbd5e1;
          }

          .clauses-table td {
            padding: 10px;
            border: 1px solid #cbd5e1;
            vertical-align: top;
          }

          .clause-order {
            width: 56px;
            text-align: center;
            font-weight: 700;
          }

          .clause-title {
            font-weight: 700;
            margin-bottom: 5px;
            color: #0f172a;
          }

          .clause-content {
            white-space: pre-line;
            text-align: justify;
            color: #1f2937;
          }

          /* Khung dấu mộc màu xanh khi đủ 2 chữ ký hợp lệ */
          .valid-seal-wrapper {
            margin: 22px 0 12px;
            text-align: center;
          }

          .valid-seal {
            display: inline-block;
            border: 3px double #15803d;
            background: #f0fdf4;
            color: #166534;
            border-radius: 10px;
            padding: 12px 26px;
            font-family: "Segoe UI", system-ui, sans-serif;
            box-shadow: 0 4px 12px rgba(21, 128, 61, 0.12);
          }

          .valid-seal-title {
            font-size: 16px;
            font-weight: 800;
            letter-spacing: 0.8px;
            text-transform: uppercase;
            margin: 0 0 3px;
          }

          .valid-seal-sub {
            font-size: 12px;
            color: #15803d;
            margin: 0;
          }

          /* Khu vực chữ ký 2 bên */
          .signatures-table {
            width: 100%;
            border-collapse: collapse;
            margin-top: 22px;
            page-break-inside: avoid;
          }

          .signatures-table td {
            width: 50%;
            vertical-align: top;
            padding: 8px 12px;
            text-align: center;
          }

          .sig-header {
            font-size: 14px;
            font-weight: 700;
            text-transform: uppercase;
            margin-bottom: 4px;
          }

          .sig-sub {
            font-size: 12.5px;
            font-style: italic;
            color: #4b5563;
            margin-bottom: 12px;
          }

          .sig-box-valid {
            border: 2px solid #16a34a;
            background: #f0fdf4;
            border-radius: 8px;
            padding: 10px 12px;
            text-align: left;
            font-family: "Segoe UI", system-ui, sans-serif;
            font-size: 12px;
            color: #14532d;
          }

          .sig-box-tampered {
            border: 2px solid #dc2626;
            background: #fef2f2;
            border-radius: 8px;
            padding: 10px 12px;
            text-align: left;
            font-family: "Segoe UI", system-ui, sans-serif;
            font-size: 12px;
            color: #991b1b;
          }

          .sig-box-pending {
            border: 1.5px dashed #94a3b8;
            background: #f8fafc;
            border-radius: 8px;
            padding: 22px 12px;
            font-family: "Segoe UI", system-ui, sans-serif;
            font-size: 12.5px;
            color: #64748b;
          }

          .sig-status-badge {
            font-weight: 800;
            font-size: 12.5px;
            margin-bottom: 4px;
          }

          .sig-rep-name {
            margin-top: 12px;
            font-weight: 700;
            font-size: 14px;
          }

          .doc-footer {
            margin-top: 26px;
            padding-top: 10px;
            border-top: 1px solid #e2e8f0;
            font-family: "Segoe UI", system-ui, sans-serif;
            font-size: 11px;
            color: #64748b;
            display: flex;
            justify-content: space-between;
          }

          /* Chuẩn hóa khi In / Lưu PDF */
          @page {
            size: A4;
            margin: 14mm;
          }

          @media print {
            body {
              background: #ffffff;
              padding: 0;
              margin: 0;
              -webkit-print-color-adjust: exact;
              print-color-adjust: exact;
            }

            .valid-seal,
            .tamper-banner,
            .sig-box-valid,
            .sig-box-tampered,
            .summary-box,
            .clauses-table th {
              -webkit-print-color-adjust: exact;
              print-color-adjust: exact;
            }

            .no-print {
              display: none !important;
            }

            .a4-page {
              width: 100%;
              min-height: auto;
              margin: 0;
              padding: 0;
              box-shadow: none;
              border-radius: 0;
            }

            .tamper-banner {
              max-width: 100%;
              margin-bottom: 12px;
              box-shadow: none;
            }
          }
        </style>
      </head>
      <body>
        <!-- Thanh thao tác (tự ẩn khi in) -->
        <div class="toolbar no-print">
          <div class="toolbar-info">
            <strong>E-Contract Hub</strong>
            <span class="toolbar-badge">
              <xsl:value-of select="c:Metadata/c:ContractId" />
            </span>
            <span class="toolbar-badge">
              Phiên bản v<xsl:value-of select="c:Metadata/c:CurrentVersion" />
            </span>
          </div>
          <button type="button" class="btn-print" onclick="window.print()">
            In / Lưu PDF (Khổ A4)
          </button>
        </div>

        <!-- Banner cảnh báo đỏ khi IsTampered = true -->
        <xsl:if test="$isTamperedFlag">
          <div class="tamper-banner">
            <div class="tamper-banner-title">
              CẢNH BÁO: HỢP ĐỒNG BỊ GIẢ MẠO (TAMPERED)
            </div>
            <p class="tamper-banner-desc">
              Hệ thống xác thực W3C XMLDSig phát hiện nội dung tệp XML đã bị chỉnh sửa trái phép sau khi ký số.
              Toàn bộ chữ ký điện tử trong văn bản này KHÔNG còn giá trị pháp lý!
            </p>
          </div>
        </xsl:if>

        <!-- Trang A4 -->
        <div class="a4-page">
          <xsl:if test="$isTamperedFlag">
            <div class="tamper-watermark">HỢP ĐỒNG BỊ GIẢ MẠO</div>
          </xsl:if>

          <div class="a4-content">
            <!-- Quốc hiệu - Tiêu ngữ -->
            <div class="national-header">
              <p class="national-name">CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM</p>
              <p class="national-motto">Độc lập - Tự do - Hạnh phúc</p>
              <div class="motto-line"></div>
            </div>

            <!-- Tiêu đề hợp đồng -->
            <div class="contract-heading">
              <h1 class="contract-title">
                <xsl:value-of select="c:Metadata/c:Title" />
              </h1>
              <div class="contract-meta-sub">
                <strong>Số hợp đồng:</strong>&#160;<xsl:value-of select="c:Metadata/c:ContractId" />
                &#160;&#160;|&#160;&#160;
                <strong>Phiên bản:</strong>&#160;v<xsl:value-of select="c:Metadata/c:CurrentVersion" />
                <xsl:if test="string-length(normalize-space(c:Metadata/c:ContractType)) &gt; 0">
                  &#160;&#160;|&#160;&#160;
                  <strong>Loại:</strong>&#160;<xsl:value-of select="c:Metadata/c:ContractType" />
                </xsl:if>
              </div>
            </div>

            <!-- Hộp tóm tắt giá trị và thời hạn -->
            <div class="summary-box">
              <div class="summary-row">
                <div class="summary-cell">
                  <div class="summary-label">Giá trị hợp đồng</div>
                  <div class="summary-value money">
                    <xsl:value-of select="format-number(c:Metadata/c:TotalValue, '#,##0.##')" />&#160;<xsl:value-of select="c:Metadata/c:Currency" />
                  </div>
                </div>
                <div class="summary-cell">
                  <div class="summary-label">Ngày hiệu lực</div>
                  <div class="summary-value">
                    <xsl:call-template name="format-vi-date">
                      <xsl:with-param name="isoDate" select="c:Metadata/c:EffectiveDate" />
                    </xsl:call-template>
                  </div>
                </div>
                <div class="summary-cell">
                  <div class="summary-label">Ngày hết hạn</div>
                  <div class="summary-value">
                    <xsl:choose>
                      <xsl:when test="string-length(normalize-space(c:Metadata/c:ExpirationDate)) &gt; 0">
                        <xsl:call-template name="format-vi-date">
                          <xsl:with-param name="isoDate" select="c:Metadata/c:ExpirationDate" />
                        </xsl:call-template>
                      </xsl:when>
                      <xsl:otherwise>Không xác định</xsl:otherwise>
                    </xsl:choose>
                  </div>
                </div>
                <div class="summary-cell">
                  <div class="summary-label">Tình trạng ký số</div>
                  <div class="summary-value">
                    <xsl:choose>
                      <xsl:when test="$isTamperedFlag">Bị giả mạo</xsl:when>
                      <xsl:when test="$isFullySignedValid">Đã ký đủ 2 bên</xsl:when>
                      <xsl:when test="$sigCount = 1">Đã ký 1/2 bên</xsl:when>
                      <xsl:otherwise>Chưa ký số</xsl:otherwise>
                    </xsl:choose>
                  </div>
                </div>
              </div>
            </div>

            <!-- Phần I: Thông tin các bên tham gia -->
            <div class="section-heading">I. Thông tin các bên tham gia ký kết</div>

            <xsl:apply-templates select="c:Parties/c:SideA">
              <xsl:with-param name="partyTitle">
                <xsl:choose>
                  <xsl:when test="string-length(normalize-space(c:Parties/c:SideA/@roleLabel)) &gt; 0">
                    <xsl:value-of select="concat('BÊN A (', c:Parties/c:SideA/@roleLabel, ')')" />
                  </xsl:when>
                  <xsl:otherwise>BÊN A (BÊN CUNG CẤP / BÊN THỨ NHẤT)</xsl:otherwise>
                </xsl:choose>
              </xsl:with-param>
            </xsl:apply-templates>

            <xsl:apply-templates select="c:Parties/c:SideB">
              <xsl:with-param name="partyTitle">
                <xsl:choose>
                  <xsl:when test="string-length(normalize-space(c:Parties/c:SideB/@roleLabel)) &gt; 0">
                    <xsl:value-of select="concat('BÊN B (', c:Parties/c:SideB/@roleLabel, ')')" />
                  </xsl:when>
                  <xsl:otherwise>BÊN B (BÊN SỬ DỤNG / BÊN THỨ HAI)</xsl:otherwise>
                </xsl:choose>
              </xsl:with-param>
            </xsl:apply-templates>

            <!-- Phần II: Bảng điều khoản hợp đồng -->
            <div class="section-heading">II. Các điều khoản của hợp đồng</div>

            <table class="clauses-table">
              <thead>
                <tr>
                  <th class="clause-order">STT</th>
                  <th>Nội dung điều khoản</th>
                </tr>
              </thead>
              <tbody>
                <xsl:for-each select="c:Clauses/c:Clause">
                  <xsl:sort select="@order" data-type="number" order="ascending" />
                  <tr>
                    <td class="clause-order">
                      <xsl:value-of select="@order" />
                    </td>
                    <td>
                      <div class="clause-title">
                        <xsl:value-of select="c:Title" />
                      </div>
                      <div class="clause-content">
                        <xsl:value-of select="c:Content" />
                      </div>
                    </td>
                  </tr>
                </xsl:for-each>
              </tbody>
            </table>

            <!-- Khung dấu mộc màu xanh khi đủ 2 chữ ký hợp lệ -->
            <xsl:if test="$isFullySignedValid">
              <div class="valid-seal-wrapper">
                <div class="valid-seal">
                  <div class="valid-seal-title">&#10004; ĐÃ KÝ SỐ HỢP LỆ</div>
                  <p class="valid-seal-sub">
                    Hợp đồng điện tử đã được xác thực toàn vẹn bởi cả 2 bên theo chuẩn W3C XMLDSig (RSA-SHA256).
                  </p>
                </div>
              </div>
            </xsl:if>

            <!-- Phần III: Khu vực chữ ký số 2 bên -->
            <table class="signatures-table">
              <tr>
                <td>
                  <div class="sig-header">ĐẠI DIỆN BÊN A</div>
                  <div class="sig-sub">(Ký số điện tử xác nhận)</div>
                  <xsl:call-template name="render-signature-box">
                    <xsl:with-param name="sigNode" select="$sideASig" />
                    <xsl:with-param name="isTamperedFlag" select="$isTamperedFlag" />
                  </xsl:call-template>
                  <div class="sig-rep-name">
                    <xsl:value-of select="c:Parties/c:SideA/c:Representative" />
                  </div>
                </td>
                <td>
                  <div class="sig-header">ĐẠI DIỆN BÊN B</div>
                  <div class="sig-sub">(Ký số điện tử xác nhận)</div>
                  <xsl:call-template name="render-signature-box">
                    <xsl:with-param name="sigNode" select="$sideBSig" />
                    <xsl:with-param name="isTamperedFlag" select="$isTamperedFlag" />
                  </xsl:call-template>
                  <div class="sig-rep-name">
                    <xsl:value-of select="c:Parties/c:SideB/c:Representative" />
                  </div>
                </td>
              </tr>
            </table>

            <!-- Chân trang -->
            <div class="doc-footer">
              <span>E-Contract Hub • Tài liệu XML chuẩn namespace http://econtracthub.vn/schema/v1</span>
              <span>Mã HĐ: <xsl:value-of select="c:Metadata/c:ContractId" /> (v<xsl:value-of select="c:Metadata/c:CurrentVersion" />)</span>
            </div>
          </div>
        </div>
      </body>
    </html>
  </xsl:template>

  <!-- Template hiển thị thông tin Bên A / Bên B (hỗ trợ cả Tổ chức và Cá nhân) -->
  <xsl:template match="c:SideA | c:SideB">
    <xsl:param name="partyTitle" />
    <xsl:variable name="isInd" select="@partyType = 'Individual'" />
    <div class="party-card">
      <div class="party-card-title">
        <xsl:value-of select="$partyTitle" />
        <xsl:if test="$isInd">&#160;— CÁ NHÂN</xsl:if>
      </div>
      <table class="party-table">
        <xsl:choose>
          <xsl:when test="$isInd">
            <tr>
              <td class="label">Họ và tên:</td>
              <td><strong><xsl:value-of select="c:Representative" /></strong></td>
            </tr>
            <tr>
              <td class="label">Số CCCD / CMND / MST:</td>
              <td><xsl:value-of select="c:TaxCode" /></td>
            </tr>
          </xsl:when>
          <xsl:otherwise>
            <tr>
              <td class="label">Tên tổ chức:</td>
              <td><strong><xsl:value-of select="c:OrganizationName" /></strong></td>
            </tr>
            <tr>
              <td class="label">Mã số thuế:</td>
              <td><xsl:value-of select="c:TaxCode" /></td>
            </tr>
            <tr>
              <td class="label">Người đại diện:</td>
              <td>
                <xsl:value-of select="c:Representative" />
                <xsl:if test="string-length(normalize-space(c:Position)) &gt; 0">
                  &#160;—&#160;<em><xsl:value-of select="c:Position" /></em>
                </xsl:if>
              </td>
            </tr>
          </xsl:otherwise>
        </xsl:choose>
        <tr>
          <td class="label">Địa chỉ:</td>
          <td><xsl:value-of select="c:Address" /></td>
        </tr>
        <tr>
          <td class="label">Email / Liên hệ:</td>
          <td>
            <xsl:value-of select="c:Email" />
            <xsl:if test="string-length(normalize-space(c:Phone)) &gt; 0">
              &#160;|&#160;ĐT: <xsl:value-of select="c:Phone" />
            </xsl:if>
          </td>
        </tr>
      </table>
    </div>
  </xsl:template>

  <!-- Template hiển thị ô chữ ký số từng bên -->
  <xsl:template name="render-signature-box">
    <xsl:param name="sigNode" />
    <xsl:param name="isTamperedFlag" />

    <xsl:choose>
      <xsl:when test="$sigNode">
        <xsl:variable name="info" select="$sigNode/ds:Object/c:SignerInfo" />
        <xsl:choose>
          <xsl:when test="$isTamperedFlag">
            <div class="sig-box-tampered">
              <div class="sig-status-badge">&#10006; CHỮ KÝ KHÔNG HỢP LỆ (BỊ GIẢ MẠO)</div>
              <div><strong>Người ký:</strong>&#160;<xsl:value-of select="$info/@FullName" /></div>
              <div><strong>Email:</strong>&#160;<xsl:value-of select="$info/@Email" /></div>
              <div><strong>Thời điểm ký:</strong>&#160;
                <xsl:call-template name="format-vi-datetime">
                  <xsl:with-param name="isoDateTime" select="$info/@SignedAt" />
                </xsl:call-template>
              </div>
            </div>
          </xsl:when>
          <xsl:otherwise>
            <div class="sig-box-valid">
              <div class="sig-status-badge">&#10004; ĐÃ KÝ SỐ HỢP LỆ (RSA-SHA256)</div>
              <div><strong>Người ký:</strong>&#160;<xsl:value-of select="$info/@FullName" /></div>
              <div><strong>Email:</strong>&#160;<xsl:value-of select="$info/@Email" /></div>
              <div><strong>Thời điểm ký:</strong>&#160;
                <xsl:call-template name="format-vi-datetime">
                  <xsl:with-param name="isoDateTime" select="$info/@SignedAt" />
                </xsl:call-template>
              </div>
            </div>
          </xsl:otherwise>
        </xsl:choose>
      </xsl:when>
      <xsl:otherwise>
        <div class="sig-box-pending">
          Chưa có chữ ký số
        </div>
      </xsl:otherwise>
    </xsl:choose>
  </xsl:template>

  <!-- Định dạng ngày YYYY-MM-DD -> DD/MM/YYYY -->
  <xsl:template name="format-vi-date">
    <xsl:param name="isoDate" />
    <xsl:choose>
      <xsl:when test="string-length(normalize-space($isoDate)) &gt;= 10">
        <xsl:value-of select="concat(substring($isoDate, 9, 2), '/', substring($isoDate, 6, 2), '/', substring($isoDate, 1, 4))" />
      </xsl:when>
      <xsl:otherwise>
        <xsl:value-of select="$isoDate" />
      </xsl:otherwise>
    </xsl:choose>
  </xsl:template>

  <!-- Định dạng ngày giờ ISO-8601 YYYY-MM-DDTHH:mm:ssZ -> DD/MM/YYYY HH:mm:ss UTC -->
  <xsl:template name="format-vi-datetime">
    <xsl:param name="isoDateTime" />
    <xsl:choose>
      <xsl:when test="string-length(normalize-space($isoDateTime)) &gt;= 19">
        <xsl:value-of select="concat(substring($isoDateTime, 9, 2), '/', substring($isoDateTime, 6, 2), '/', substring($isoDateTime, 1, 4), ' ', substring($isoDateTime, 12, 8), ' UTC')" />
      </xsl:when>
      <xsl:otherwise>
        <xsl:value-of select="$isoDateTime" />
      </xsl:otherwise>
    </xsl:choose>
  </xsl:template>

</xsl:stylesheet>
