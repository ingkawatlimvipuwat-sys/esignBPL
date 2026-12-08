# Open items at handover / รายการที่ยังค้างอยู่ ณ วันส่งมอบ

Handed over to IT on 2026-12-08. Code state: Stages 0–3 (register, permissions, paper signing, electronic signing) built and tested on a developer machine with synthetic data only. Last recorded test run: 2026-11-17 (backend 485 passed, frontend 93 passed, end-to-end 3 passed; one end-to-end run once failed in the paper scenario, cause not found). Tests were not re-run at handover.

ส่งมอบให้ฝ่าย IT วันที่ 8 ธ.ค. 2569 สถานะโค้ด: ขั้นที่ 0–3 (ทะเบียนเอกสาร สิทธิ์การเข้าถึง การเซ็นบนกระดาษ การลงนามอิเล็กทรอนิกส์) สร้างและทดสอบแล้วบนเครื่องนักพัฒนาด้วยข้อมูลสมมติเท่านั้น ผลทดสอบล่าสุดที่บันทึกไว้: 17 พ.ย. 2569 (หลังบ้าน ผ่าน 485, หน้าเว็บ ผ่าน 93, ทดสอบครบวงจร ผ่าน 3; เคยล้มเหลวหนึ่งครั้งในสถานการณ์เซ็นกระดาษ ยังไม่พบสาเหตุ) ไม่ได้รันทดสอบซ้ำในวันส่งมอบ

Details / รายละเอียด: `README.md` (Status), `docs/HANDOFF.md`, `docs/DECISIONS.md`, `docs/THREAT-MODEL.md`, `docs/operations/`.

---

## 1. Needs IT before any real-data pilot / ต้องให้ IT ดำเนินการก่อนทดลองใช้กับข้อมูลจริง

| # | English | ไทย | Ref |
|---|---|---|---|
| 1 | Company identity provider (OpenID Connect) with MFA; account creation, offboarding and recovery. Never tested against a real provider, including the "confirm identity again before signing" step. | ระบบล็อกอินกลาง (OpenID Connect) พร้อม MFA และขั้นตอนสร้าง/ปิด/กู้คืนบัญชี ยังไม่เคยทดสอบกับระบบจริง รวมถึงขั้นตอน "ยืนยันตัวตนอีกครั้งก่อนลงนาม" | D-042, [IT1] |
| 2 | SMB file share plus a service account; test on that share that saved files can never be overwritten (atomic no-replace, hard links, permissions, speed). | โฟลเดอร์แชร์ SMB และบัญชีบริการ ต้องทดสอบบนแชร์จริงว่าไฟล์ที่บันทึกแล้วจะไม่ถูกเขียนทับ (การเขียนแบบไม่แทนที่, hard link, สิทธิ์, ความเร็ว) | D-012, D-029 |
| 3 | Application server, PostgreSQL 16 (not on the share), internal DNS name and HTTPS certificate. | เครื่องเซิร์ฟเวอร์สำหรับระบบ, PostgreSQL 16 (ไม่อยู่บนแชร์), ชื่อเว็บภายใน (DNS) และใบรับรอง HTTPS | — |
| 4 | Internal malware scanner behind `IMalwareScanner`. Until then every upload is rejected outside Development. | บริการสแกนไวรัสภายในบริษัท ต่อผ่าน `IMalwareScanner` ถ้ายังไม่มี ระบบจะปฏิเสธการอัปโหลดทั้งหมด (นอกโหมดพัฒนา) | — |
| 5 | Two database roles: migration owner, and a runtime role limited to SELECT/INSERT on `audit_events`. | บัญชีฐานข้อมูล 2 บัญชี: บัญชีติดตั้ง/อัปเดตโครงสร้าง และบัญชีใช้งานประจำที่ทำได้เพียง SELECT/INSERT บน `audit_events` | D-009 |
| 6 | Backup policy: encryption, off-site copy, retention, RTO and RPO. Scripts exist and were verified locally. | นโยบายสำรองข้อมูล: เข้ารหัส, เก็บสำเนานอกสถานที่, ระยะเวลาเก็บ, RTO และ RPO (มีสคริปต์และทดสอบกู้คืนบนเครื่องทดสอบแล้ว) | `docs/operations/BACKUP-RESTORE.md` |
| 7 | Schedule and alert the upload reconciler (built and tested, nothing runs it). | ตั้งเวลาและการแจ้งเตือนให้งานตรวจความสอดคล้องไฟล์กับฐานข้อมูล (สร้างและทดสอบแล้ว แต่ยังไม่มีอะไรเรียกใช้) | D-030 |
| 8 | Remote access from outside the office (VPN or other). Undecided. | การเข้าใช้จากนอกบริษัท (VPN หรือวิธีอื่น) ยังไม่ได้ตัดสินใจ | D-004 |
| 9 | Company seal (certificate) on the final signed PDF: not built. | ตราประทับบริษัท (ใบรับรอง) บน PDF ที่ลงนามเสร็จ: ยังไม่ได้สร้าง | [IT2] |
| 10 | Notifications (email or other): not built. | การแจ้งเตือน (อีเมลหรือช่องทางอื่น): ยังไม่ได้สร้าง | [IT3] |
| 11 | Rate limiting: not built. | การจำกัดจำนวนครั้งการเรียกใช้ (rate limiting): ยังไม่ได้สร้าง | `docs/THREAT-MODEL.md` |

## 2. Testing not yet done / การทดสอบที่ยังไม่ได้ทำ

| # | English | ไทย |
|---|---|---|
| 1 | Signing on real phones, tablets and laptops over the VPN (`docs/operations/DEVICE-TEST-CHECKLIST.md`, never run). | การลงนามบนมือถือ แท็บเล็ต และโน้ตบุ๊กจริงผ่าน VPN (`docs/operations/DEVICE-TEST-CHECKLIST.md` ยังไม่เคยทดสอบ) |
| 2 | Native Thai review of all Stage 2 and Stage 3 wording (`frontend/src/i18n/th.json`, signing intent text in `SigningEndpoints.IntentTexts`, evidence page in `FinalPdfBuilder`), and a look at Thai tone-mark placement on a real evidence page. | ให้ผู้ใช้ภาษาไทยตรวจข้อความทั้งหมดของขั้นที่ 2 และ 3 (`frontend/src/i18n/th.json`, ข้อความยืนยันเจตนาใน `SigningEndpoints.IntentTexts`, หน้าหลักฐานใน `FinalPdfBuilder`) และตรวจตำแหน่งวรรณยุกต์บนหน้าหลักฐานจริง |
| 3 | Production-like run with the real identity provider: unknown account, expired session, logout. | ทดสอบแบบใกล้เคียงระบบจริงกับระบบล็อกอินจริง: บัญชีที่ไม่รู้จัก, เซสชันหมดอายุ, การออกจากระบบ |
| 4 | One unexplained end-to-end failure (paper scenario, 2026-11-17); treat as a possible timing flake. | การทดสอบครบวงจรล้มเหลวหนึ่งครั้งโดยไม่ทราบสาเหตุ (สถานการณ์เซ็นกระดาษ, 17 พ.ย. 2569) อาจเป็นปัญหาจังหวะเวลา |

## 3. Waiting on the product owner / รอการตัดสินใจจากเจ้าของโครงการ

| # | English | ไทย | Ref |
|---|---|---|---|
| 1 | Review the electronic-signing defaults; main one: a route is final by default, so the last signature completes the document. | ทบทวนค่าเริ่มต้นของการลงนามอิเล็กทรอนิกส์ ข้อหลัก: เส้นทางลงนามถือเป็นชุดสุดท้ายโดยค่าเริ่มต้น ลายเซ็นสุดท้ายจะทำให้เอกสารเสร็จสมบูรณ์ทันที | D-041 |
| 2 | Secretary role: on hold until scope is decided (what a secretary may see, upload, route, download). | บทบาทเลขานุการ: ระงับไว้จนกว่าจะกำหนดขอบเขต (เห็นอะไร, อัปโหลด, จัดเส้นทางลงนาม, ดาวน์โหลดได้หรือไม่) | D-035 |
| 3 | Classification effects and retention rules. | ผลของระดับชั้นความลับ และระยะเวลาการเก็บรักษาเอกสาร | `docs/design/DOCUMENT-MANAGEMENT-DESIGN.md` §12 |

## 4. Known limits / ข้อจำกัดที่ทราบอยู่แล้ว

- A database or host administrator can read or alter data; signature records are hash-chained so edits are detectable, but not prevented. An independent copy of the evidence is not built.
- ผู้ดูแลฐานข้อมูลหรือเครื่องเซิร์ฟเวอร์สามารถอ่านหรือแก้ไขข้อมูลได้ บันทึกลายเซ็นเชื่อมกันด้วยค่าแฮช จึงตรวจพบการแก้ไขได้ แต่ป้องกันไม่ได้ ยังไม่มีสำเนาหลักฐานแยกเก็บอิสระ
- `docs/IT-BRIEFING-TH.md` is dated 2026-11-04 and predates electronic signing; this file supersedes its "next steps" section.
- `docs/IT-BRIEFING-TH.md` ลงวันที่ 4 พ.ย. 2569 ก่อนมีการลงนามอิเล็กทรอนิกส์ ให้ใช้ไฟล์นี้แทนหัวข้อ "ขั้นต่อไป" ในเอกสารนั้น
