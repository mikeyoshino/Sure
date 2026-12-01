# Sure — โครงสร้างฐานข้อมูลที่ปรับ Normalization แล้ว

ปรับปรุง 1 ธันวาคม 2569 · ใช้แทนแบบ 6 ตารางเดิม · อ้างอิง UI Sure ปัจจุบัน

## ข้อสรุป

**แนะนำ 10 ตารางสำหรับฟังก์ชันเดิม โดยลด `orders` จาก 30 เหลือ 10 คอลัมน์ รวม PK และ timestamps แล้ว**

เพิ่ม `product_photos`, `order_agreements`, `order_shipments`, `order_issues` เพื่อแยกข้อมูลตามหน้าที่ เอกสารนี้เป็นแบบสำหรับทำ API/ฐานข้อมูล ส่วน HTML ยังเป็นต้นแบบข้อมูลในหน่วยความจำ

## หลักที่ใช้

Normalization พิจารณาการพึ่งพากันของข้อมูลและความซ้ำซ้อน ไม่ได้วัดจากจำนวนคอลัมน์เพียงอย่างเดียว [1]

- แยกรูปที่เป็นชุดซ้ำ 1:N และตัด seller_id ที่อนุมานจาก product ได้
- แยกข้อตกลง การจัดส่ง และปัญหาแบบ 1:1/0..1 ตามหน้าที่และวงจรข้อมูล การแยกแบบนี้เป็น vertical decomposition ด้วย ไม่ได้แปลว่าตารางเดิมผิด 3NF ทุกส่วน
- คง `product_snapshot` JSONB เฉพาะเอกสารหลักฐาน ณ เวลาซื้อ จึงไม่ได้อ้างว่า normalize ข้อมูลภายใน JSON ทุกชั้น
- เงินใน agreement คือยอดที่ตกลง ส่วนเงินใน payments/payouts คือข้อเท็จจริงของธุรกรรม ใช้ตรวจเทียบกัน

## ตารางทั้งหมด

จำนวนคอลัมน์รวม PK และคอลัมน์เวลาครบแล้ว

| ตาราง | จำนวน | หน้าที่ | ผลการตรวจ |
|---|---:|---|---|
| `users` | 14 | บัญชีสมาชิกที่ซื้อและขายได้ | คงไว้ ข้อมูลขึ้นกับสมาชิกแต่ละคน |
| `seller_bank_accounts` | 11 | บัญชีรับเงินและผลตรวจ | คงไว้ เปลี่ยนบัญชีด้วยการสร้างแถวใหม่ |
| `products` | 16 | รายการขายปัจจุบัน | ตัด photos JSONB ออก |
| `product_photos` | 8 | รูป ลำดับ และรูปตำหนิ | เพิ่มแบบ 1:N |
| `orders` | 10 | ตัวตนและวงจรของคำสั่งซื้อ | ลดจาก 30 เหลือ 10 คอลัมน์ |
| `order_agreements` | 11 | ข้อตกลงที่ตรึงตอนซื้อ | แยกจาก orders แบบ 1:1 |
| `order_shipments` | 10 | ผู้รับ ที่อยู่ และพัสดุ | แยกจาก orders แบบ 1:1 |
| `order_issues` | 5 | ปัญหาและผลการตัดสิน | แยกแบบ 0..1 |
| `payments` | 14 | ธุรกรรมรับชำระจากผู้ซื้อ | เพิ่ม applied_at เพื่อระบุธุรกรรมที่นำไปชำระ order |
| `payouts` | 13 | คำสั่งจ่ายให้ผู้ขาย | ตัด seller_id และ destination_snapshot; เพิ่ม provider |


## ความสัมพันธ์และข้อกำหนดร่วม

| ความสัมพันธ์ | จำนวน | เงื่อนไข |
|---|---|---|
| users → products / orders / seller_bank_accounts | 1:N | สมาชิกขาย ซื้อ และมีประวัติบัญชีรับเงินได้หลายแถว |
| products → product_photos | 1:0..6 | เปิดขายต้องมีอย่างน้อยหนึ่งรูป |
| products → orders | 1:N ในประวัติ | มี order ที่ถือสิทธิ์ซื้อ/ขายสำเร็จได้ไม่เกินหนึ่ง ส่วน order ยกเลิกเก็บไว้ได้ |
| orders → order_agreements | 1:1 | สร้างพร้อม order ใน transaction เดียว |
| orders → order_shipments | 1:1 | ทุก order ใน UI นี้เป็นแบบจัดส่ง |
| orders → order_issues | 1:0..1 | แจ้งปัญหาหนึ่งเรื่องต่อ order |
| orders → payments | 1:N | หลาย attempt แต่ apply ได้หนึ่งรายการ |
| orders → payouts | 1:N | เก็บ attempt ที่ล้มเหลวและการลองใหม่ที่อนุญาต |

`order_agreements`, `order_shipments`, `order_issues` ใช้ **order_id เป็นทั้ง PK/FK** ไม่มี UUID id ซ้ำอีกช่อง PK/FK บังคับได้ว่าไม่เกินหนึ่งแถวต่อ order ส่วนการต้องมี agreement/shipment ครบต้องทำตอนสร้าง order ใน transaction [2]

- PK ใช้ UUID ที่แอปสร้าง; เงินใช้ bigint หน่วยสตางค์; ขอบเขตนี้ใช้ THB
- เวลาใช้ timestamptz; แสดงเขตเวลาไทย; default ของ updated_at ไม่อัปเดตเองเมื่อแก้แถว
- ตารางด้านล่างแสดง field ทุกช่อง รวม id/timestamps ไม่ต้องบวก field ส่วนกลางเพิ่ม
- NULL ใช้กับเหตุการณ์ที่ยังไม่เกิด/ข้อมูลร่างที่ยังไม่กรอก
- สถานะกำหนดด้วย CHECK และโค้ด ไม่สร้าง master table ทุกสถานะ

## Field เดิมของ orders ย้ายไปไหน

| Field เดิม | ตำแหน่งใหม่ |
|---|---|
| product_revision, product_snapshot | order_agreements |
| currency, item_price_minor, shipping_fee_minor, buyer_fee_minor, seller_fee_minor | order_agreements |
| inspection_hours, terms_version, agreed_at | order_agreements |
| recipient_snapshot | order_shipments.recipient_name / recipient_phone_e164 / recipient_address |
| carrier, tracking_number, shipped_at, delivered_at | order_shipments |
| issue_description, issue_opened_at, issue_resolved_at | order_issues.description / opened_at / resolved_at |
| seller_id | ตัดออก อ่านผ่าน products.seller_id |
| inspection_deadline_at | ตัดคอลัมน์ คำนวณจาก delivered_at + inspection_hours |
| order_number, product_id, buyer_id, status, reservation_expires_at, buyer_confirmed_at, release_eligible_at | คงใน orders |

## รายละเอียดทุกตาราง


### 1. `orders` — 10 คอลัมน์

ตัวตนและวงจรของคำสั่งซื้อ

| Field | Type / Key | NULL | ความหมาย |
|---|---|---|---|
| `id` | `uuid` PK | ไม่ได้ | รหัสภายใน แอปสร้าง UUID |
| `order_number` | `text` UNIQUE | ไม่ได้ | เลขรายการที่ผู้ใช้เห็น |
| `product_id` | `uuid` FK → products.id | ไม่ได้ | สินค้าหนึ่งชิ้นของคำสั่งซื้อ |
| `buyer_id` | `uuid` FK → users.id | ไม่ได้ | ผู้ซื้อ |
| `status` | `text` | ไม่ได้ | awaiting_payment / awaiting_shipment / shipped / inspection / issue_open / completed / cancelled |
| `reservation_expires_at` | `timestamptz` | ได้ | หมดเวลาจองระหว่างรอชำระ; ต้องมีเมื่อ awaiting_payment |
| `buyer_confirmed_at` | `timestamptz` | ได้ | เวลาผู้ซื้อยืนยันว่าสินค้าตรงตามที่ตกลง |
| `release_eligible_at` | `timestamptz` | ได้ | เวลาผ่านเงื่อนไขให้เริ่มจ่ายผู้ขาย ยังไม่ใช่เวลาเงินถึงบัญชี |
| `created_at` | `timestamptz` | ไม่ได้ | เวลาสร้างแถว |
| `updated_at` | `timestamptz` | ไม่ได้ | เวลาแก้ไขล่าสุด แอปต้องอัปเดตเอง |

`status` เป็นสรุป workflow ต้องเปลี่ยนใน transaction เดียวกับข้อมูลที่เกี่ยวข้อง ไม่ใช้แทนผลเงินจริง โดย completed หมายถึงผ่านเงื่อนไขให้เริ่มจ่าย ไม่ใช่ยืนยันว่าเงินถึงผู้ขาย

ตัด seller_id ได้เมื่อ **products.seller_id เปลี่ยนไม่ได้ตลอดอายุรายการ** หากเจ้าของใหม่ขายต่อ ให้สร้าง product ใหม่


### 2. `order_agreements` — 11 คอลัมน์

ข้อตกลงที่ตรึงตอนซื้อ

| Field | Type / Key | NULL | ความหมาย |
|---|---|---|---|
| `order_id` | `uuid` PK FK → orders.id | ไม่ได้ | ใช้รหัส order เป็นทั้ง PK และ FK ไม่เพิ่ม id อีกช่อง |
| `product_revision` | `integer` | ไม่ได้ | revision ของรายการขายที่ผู้ซื้อตกลง |
| `product_snapshot` | `jsonb` | ไม่ได้ | เอกสารสินค้า รูป และตำหนิ ณ ตอนซื้อ เป็น JSONB object |
| `currency` | `char(3)` | ไม่ได้ | สกุลเงิน ขอบเขตนี้ใช้ THB |
| `item_price_minor` | `bigint` | ไม่ได้ | ราคาสินค้าที่ตกลงและตรึงแล้ว |
| `shipping_fee_minor` | `bigint` | ไม่ได้ | ค่าส่งที่ตกลง |
| `buyer_fee_minor` | `bigint` | ไม่ได้ | ค่าบริการที่เก็บผู้ซื้อ |
| `seller_fee_minor` | `bigint` | ไม่ได้ | ค่าบริการที่หักผู้ขาย |
| `inspection_hours` | `integer` | ไม่ได้ | ชั่วโมงตรวจรับที่ตกลงและตรึงแล้ว |
| `terms_version` | `text` | ไม่ได้ | เวอร์ชันเงื่อนไขซื้อขาย |
| `agreed_at` | `timestamptz` | ไม่ได้ | เวลาตรึงข้อตกลงก่อนสร้างคำขอชำระ |

ไม่มี updated_at เพราะข้อตกลงนี้ต้องไม่แก้ย้อนหลัง การไม่มีคอลัมน์นี้ไม่ได้บังคับ immutability เอง ต้องจำกัด write path/สิทธิ์หรือทำ trigger ตอน implement

product_snapshot เก็บ title, description, condition, has_defects, defects_description, seller_display_name, seller_verification_status และ photos[] ที่มี photo_id, storage_key, sort_order, caption, is_defect ไม่ใส่ราคา ที่อยู่ หรือสถานะจ่ายซ้ำใน JSON

นี่เป็นสำเนาข้อเท็จจริง ณ เวลาซื้อ การแก้ product/ชื่อผู้ขายในปัจจุบันต้องไม่แก้หลักฐานเก่า และต้องรักษาไฟล์ bytes เดิมไว้ตาม storage_key ด้วย การคัดลอก JSON แต่เขียนทับไฟล์ไม่รักษาหลักฐาน


### 3. `order_shipments` — 10 คอลัมน์

ผู้รับ ที่อยู่ และพัสดุ

| Field | Type / Key | NULL | ความหมาย |
|---|---|---|---|
| `order_id` | `uuid` PK FK → orders.id | ไม่ได้ | หนึ่งชุดผู้รับ/พัสดุต่อ order ใน UI ปัจจุบัน |
| `recipient_name` | `text` | ไม่ได้ | ชื่อผู้รับของรายการนี้ |
| `recipient_phone_e164` | `text` | ไม่ได้ | เบอร์ผู้รับของรายการนี้ |
| `recipient_address` | `text` | ไม่ได้ | ที่อยู่ตามช่องข้อความของ UI |
| `carrier` | `text` | ได้ | ขนส่ง |
| `tracking_number` | `text` | ได้ | เลขพัสดุ |
| `shipped_at` | `timestamptz` | ได้ | เวลาส่งสินค้า |
| `delivered_at` | `timestamptz` | ได้ | เวลาส่งถึงที่ระบบตรวจยืนยันได้ |
| `created_at` | `timestamptz` | ไม่ได้ | เวลาสร้างแถว |
| `updated_at` | `timestamptz` | ไม่ได้ | เวลาแก้ไขล่าสุด แอปต้องอัปเดตเอง |

ผู้รับอาจเป็นคนละคนกับผู้ซื้อ จึงไม่อ่านชื่อ/เบอร์ปัจจุบันจาก users มาแทน ที่อยู่นี้เป็นข้อมูลของพัสดุรายการนั้น ไม่ใช่สมุดที่อยู่ผู้ใช้

ที่อยู่ text สอดคล้องกับช่อง UI ปัจจุบัน หากเพิ่มช่องจังหวัด/รหัสไปรษณีย์สำหรับค้นหาและจัดส่งจริง ค่อยแยกตามข้อมูลที่ใช้

delivered_at ต้องมาจากเหตุการณ์ที่ตรวจสอบได้ ไม่ให้ผู้ขายตั้งเวลาเองหรือเลื่อนเวลาเริ่มตรวจรับจากผลส่งถึงที่ส่งซ้ำ


### 4. `order_issues` — 5 คอลัมน์

ปัญหาและผลการตัดสิน

| Field | Type / Key | NULL | ความหมาย |
|---|---|---|---|
| `order_id` | `uuid` PK FK → orders.id | ไม่ได้ | มีแถวเมื่อแจ้งปัญหา หนึ่งเรื่องต่อ order ตาม UI รุ่นนี้ |
| `description` | `text` | ไม่ได้ | รายละเอียดปัญหาที่ผู้ซื้อแจ้ง |
| `resolution` | `text` | ได้ | NULL = ยังไม่ตัดสิน; release_seller / refund_buyer |
| `opened_at` | `timestamptz` | ไม่ได้ | เวลาแจ้งปัญหา |
| `resolved_at` | `timestamptz` | ได้ | เวลาตัดสิน ต้องบันทึกพร้อม resolution |

ไม่เพิ่ม status ซ้ำ: resolved_at IS NULL คือปัญหาที่ยังเปิดอยู่ การตัดสินต้องใส่ resolution และ resolved_at พร้อมกัน ส่วน refund_buyer เป็นคำตัดสิน ไม่ใช่ผลคืนเงินจริง ซึ่งต้องอ่านจาก payments


### 5. `users` — 14 คอลัมน์

บัญชีสมาชิกที่ซื้อและขายได้

| Field | Type / Key | NULL | ความหมาย |
|---|---|---|---|
| `id` | `uuid` PK | ไม่ได้ | รหัสภายใน แอปสร้าง UUID |
| `auth_subject` | `text` UNIQUE | ไม่ได้ | รหัสจากระบบ Auth ที่ผูกกับสมาชิก เป็น alternate key ตามแบบเดิม |
| `phone_e164` | `text` UNIQUE | ไม่ได้ | เบอร์มือถือมาตรฐาน +66; ไม่ใช้เป็น PK |
| `phone_verified_at` | `timestamptz` | ไม่ได้ | เวลายืนยัน OTP สำเร็จ |
| `display_name` | `text` | ไม่ได้ | ชื่อที่แสดง ไม่ใช่ชื่อทางกฎหมายโดยอัตโนมัติ |
| `account_status` | `text` | ไม่ได้ | active / suspended / closed |
| `seller_status` | `text` | ไม่ได้ | not_started / pending / verified / rejected |
| `verification_reference` | `text` | ได้ | รหัสอ้างอิงผลตรวจผู้ขาย |
| `terms_version` | `text` | ไม่ได้ | เวอร์ชันเงื่อนไขที่บันทึกตอนสมัคร |
| `terms_accepted_at` | `timestamptz` | ไม่ได้ | เวลายอมรับเงื่อนไข |
| `privacy_notice_version` | `text` | ไม่ได้ | เวอร์ชันประกาศที่แสดง |
| `privacy_notice_shown_at` | `timestamptz` | ไม่ได้ | เวลาที่แสดงประกาศ แยกจากความยินยอมการตลาด |
| `created_at` | `timestamptz` | ไม่ได้ | เวลาสร้างแถว |
| `updated_at` | `timestamptz` | ไม่ได้ | เวลาแก้ไขล่าสุด แอปต้องอัปเดตเอง |

คงตารางนี้ไว้ สมาชิกคนเดียวซื้อและขายได้ ไม่แยก buyer_profiles / seller_profiles และไม่ใช้ role ที่เลือกได้อย่างเดียว ข้อมูล OTP/session อยู่ระบบ Auth ไม่เก็บ OTP อ่านได้หรือ wallet_balance ใน users

auth_subject คงสัญญาเชื่อม Auth จากแบบเดิม ส่วนชุด terms/privacy นี้บันทึกข้อมูลที่ยอมรับ/แสดงตอนสมัคร ไม่ใช่ประวัติ policy ทุกเวอร์ชัน


### 6. `seller_bank_accounts` — 11 คอลัมน์

บัญชีรับเงินและผลตรวจ

| Field | Type / Key | NULL | ความหมาย |
|---|---|---|---|
| `id` | `uuid` PK | ไม่ได้ | รหัสภายใน แอปสร้าง UUID |
| `user_id` | `uuid` FK → users.id | ไม่ได้ | เจ้าของบัญชีรับเงิน |
| `bank_code` | `text` | ไม่ได้ | รหัสธนาคาร |
| `account_holder_name` | `text` | ไม่ได้ | ชื่อเจ้าของบัญชี |
| `account_reference` | `text` | ไม่ได้ | token/รหัสอ้างอิงเลขบัญชีในพื้นที่ข้อมูลที่ปลอดภัย |
| `account_last4` | `text` | ไม่ได้ | เลขท้าย 4 หลักสำหรับ UI |
| `verification_status` | `text` | ไม่ได้ | pending / verified / rejected |
| `verified_at` | `timestamptz` | ได้ | เวลาตรวจบัญชีสำเร็จ |
| `is_active` | `boolean` | ไม่ได้ | บัญชีที่เลือกใช้อยู่; ต้องผ่านการตรวจแล้ว |
| `created_at` | `timestamptz` | ไม่ได้ | เวลาสร้างแถว |
| `updated_at` | `timestamptz` | ไม่ได้ | เวลาแก้ไขล่าสุด แอปต้องอัปเดตเอง |

กำหนดให้ user_id, bank_code, account_holder_name, account_reference, account_last4 เป็นตัวตนของแถวที่แก้ไม่ได้ ถ้าเปลี่ยนปลายทางให้สร้างแถวใหม่แล้วสลับ active; verification_status และ is_active เปลี่ยนได้

จึงตัด payouts.destination_snapshot ได้ โดย payout ยังชี้บัญชีประวัติแถวเดิมแม้ไม่ active ห้ามลบแถวที่ถูกอ้างอิง การตัด snapshot จะถูกต้องต่อเมื่อบังคับกฎ immutable นี้จริง


### 7. `products` — 16 คอลัมน์

รายการขายปัจจุบัน

| Field | Type / Key | NULL | ความหมาย |
|---|---|---|---|
| `id` | `uuid` PK | ไม่ได้ | รหัสภายใน แอปสร้าง UUID |
| `seller_id` | `uuid` FK → users.id | ไม่ได้ | เจ้าของรายการขาย ห้ามเปลี่ยนเจ้าของแถวเดิม |
| `share_token` | `text` UNIQUE | ได้ | ค่าสุ่มของลิงก์สาธารณะ; NULL ได้ในร่าง |
| `status` | `text` | ไม่ได้ | draft / active / reserved / sold / archived |
| `title` | `text` | ได้ | ชื่อสินค้า ต้องมีเมื่อเปิดขาย |
| `description` | `text` | ได้ | รายละเอียดและอุปกรณ์ ต้องมีเมื่อเปิดขาย |
| `condition` | `text` | ได้ | like_new / good / fair; ต้องมีเมื่อเปิดขาย |
| `has_defects` | `boolean` | ได้ | คำตอบผู้ขาย; NULL = ยังไม่ตอบในร่าง |
| `defects_description` | `text` | ได้ | ต้องมีเมื่อเปิดขายและระบุว่ามีตำหนิ |
| `item_price_minor` | `bigint` | ได้ | ราคาขายปัจจุบันเป็นสตางค์ มากกว่า 0 เมื่อมีค่า |
| `shipping_fee_minor` | `bigint` | ได้ | ค่าส่งปัจจุบันเป็นสตางค์ ตั้งแต่ 0 |
| `currency` | `char(3)` | ไม่ได้ | สกุลเงิน ขอบเขตนี้ใช้ THB |
| `inspection_hours` | `integer` | ไม่ได้ | นโยบายที่เสนอในลิงก์ เช่น 24 ชั่วโมง; แพลตฟอร์มเป็นผู้กำหนด |
| `revision` | `integer` | ไม่ได้ | เพิ่มเมื่อรายละเอียด ราคา รูป หรือข้อมูลตำหนิเปลี่ยน |
| `created_at` | `timestamptz` | ไม่ได้ | เวลาสร้างแถว |
| `updated_at` | `timestamptz` | ไม่ได้ | เวลาแก้ไขล่าสุด แอปต้องอัปเดตเอง |

แยกชุดรูปที่เป็น 1:N ส่วนสภาพและคำประกาศตำหนิเป็นคุณสมบัติของสินค้าหนึ่งชิ้น จึงอยู่ใน products ได้ has_defects เป็นคำตอบที่ผู้ขายต้องเลือก ไม่เดาจากข้อความว่าง

ราคาปัจจุบันและราคาตอนซื้อเป็นคนละข้อเท็จจริงตามเวลา ไม่ซิงก์การแก้ product ไปแก้ order_agreements


### 8. `product_photos` — 8 คอลัมน์

รูป ลำดับ และรูปตำหนิ

| Field | Type / Key | NULL | ความหมาย |
|---|---|---|---|
| `id` | `uuid` PK | ไม่ได้ | รหัสภายใน แอปสร้าง UUID |
| `product_id` | `uuid` FK → products.id | ไม่ได้ | สินค้าเจ้าของรูป |
| `storage_key` | `text` | ไม่ได้ | อ้างอิงไฟล์ bytes เดิมที่ไม่ถูกเขียนทับ |
| `sort_order` | `smallint` | ไม่ได้ | ลำดับ 0–5; รูปที่มีลำดับต่ำสุดเป็นรูปปก |
| `caption` | `text` | ได้ | คำบรรยายรูป ไม่บังคับ |
| `is_defect` | `boolean` | ไม่ได้ | รูปนี้แสดงตำหนิ |
| `created_at` | `timestamptz` | ไม่ได้ | เวลาสร้างแถว |
| `updated_at` | `timestamptz` | ไม่ได้ | เวลาแก้ไขล่าสุด แอปต้องอัปเดตเอง |

id รูปคงที่เมื่อเรียงใหม่ รูปปกใช้ sort_order ต่ำสุด ไม่เพิ่ม cover_image_id ซ้ำ ช่วง 0–5 ร่วมกับ UNIQUE(product_id, sort_order) ทำให้มีได้ไม่เกิน 6 รูป และใช้ unique แบบ DEFERRABLE เพื่อสลับลำดับใน transaction [2]

ไม่เพิ่ม file_version เมื่อ storage_key ชี้ bytes เวอร์ชันเดิมที่เขียนทับไม่ได้แล้ว หาก backend เก็บไฟล์ด้วย key ที่เขียนทับได้ ต้องใช้ key ใหม่หรือเก็บ object version identifier ก่อนตัด version

ต้องตรวจว่ามีอย่างน้อยหนึ่งรูปเมื่อเปิดขาย และมีรูปตำหนิเมื่อ has_defects=true ภายใต้ product lock


### 9. `payments` — 14 คอลัมน์

ธุรกรรมรับชำระจากผู้ซื้อ

| Field | Type / Key | NULL | ความหมาย |
|---|---|---|---|
| `id` | `uuid` PK | ไม่ได้ | รหัสภายใน แอปสร้าง UUID |
| `order_id` | `uuid` FK → orders.id | ไม่ได้ | คำสั่งซื้อที่เกี่ยวข้อง |
| `provider` | `text` | ไม่ได้ | ผู้ให้บริการของธุรกรรม |
| `provider_payment_id` | `text` | ได้ | รหัสรายการรับชำระภายนอก; unique คู่กับ provider |
| `idempotency_key` | `text` UNIQUE | ไม่ได้ | รหัสคำขอ ใช้เดิมเมื่อลองคำขอเดิมซ้ำ |
| `method` | `text` | ไม่ได้ | promptpay / card |
| `amount_minor` | `bigint` | ไม่ได้ | ยอดของธุรกรรมรับชำระจริง ใช้เทียบกับข้อตกลง |
| `currency` | `char(3)` | ไม่ได้ | สกุลเงิน ขอบเขตนี้ใช้ THB |
| `status` | `text` | ไม่ได้ | pending / succeeded / failed / cancelled / refunded |
| `paid_at` | `timestamptz` | ได้ | เวลาผู้ให้บริการยืนยันรับเงิน |
| `refunded_at` | `timestamptz` | ได้ | เวลายืนยันคืนเงินเต็มจำนวน |
| `applied_at` | `timestamptz` | ได้ | เวลานำธุรกรรมนี้ไปชำระ order; มีได้หนึ่งแถวต่อ order |
| `created_at` | `timestamptz` | ไม่ได้ | เวลาสร้างแถว |
| `updated_at` | `timestamptz` | ไม่ได้ | เวลาแก้ไขล่าสุด แอปต้องอัปเดตเอง |

เก็บยอดธุรกรรมไว้เทียบกับข้อตกลงก่อน apply ไม่ถือว่า provider แจ้งสำเร็จแล้วจำนวนเงินต้องตรงอัตโนมัติ

หนึ่ง order มี applied_at IS NOT NULL ได้หนึ่งแถว และคงค่านี้ไว้แม้คืนเงิน หาก provider แจ้งเงินจริงสำเร็จซ้ำ ยังบันทึกอีกแถวได้โดย applied_at เป็น NULL แล้วส่งตรวจ/กระทบยอด ไม่ทำ fulfillment/payout ซ้ำ

UI ต้องอ่าน payment ที่ apply แล้วพร้อม status ปัจจุบัน ไม่เลือก succeeded แถวใดก็ได้ Unique index ป้องกันการ apply ซ้ำ ไม่ได้หยุดการหักเงินจริงภายนอกด้วยตัวมันเอง


### 10. `payouts` — 13 คอลัมน์

คำสั่งจ่ายให้ผู้ขาย

| Field | Type / Key | NULL | ความหมาย |
|---|---|---|---|
| `id` | `uuid` PK | ไม่ได้ | รหัสภายใน แอปสร้าง UUID |
| `order_id` | `uuid` FK → orders.id | ไม่ได้ | คำสั่งซื้อที่เกี่ยวข้อง |
| `seller_bank_account_id` | `uuid` FK → seller_bank_accounts.id | ไม่ได้ | บัญชีปลายทางแถวเดิมที่ตรึงตัวตนบัญชีไว้ |
| `provider` | `text` | ไม่ได้ | ผู้ให้บริการของธุรกรรม |
| `amount_minor` | `bigint` | ไม่ได้ | ยอดที่สั่งจ่ายจริงเป็นสตางค์ |
| `currency` | `char(3)` | ไม่ได้ | สกุลเงิน ขอบเขตนี้ใช้ THB |
| `idempotency_key` | `text` UNIQUE | ไม่ได้ | รหัสคำขอ ใช้เดิมเมื่อลองคำขอเดิมซ้ำ |
| `provider_transfer_id` | `text` | ได้ | รหัสการโอนภายนอก; unique คู่กับ provider |
| `status` | `text` | ไม่ได้ | pending / processing / succeeded / failed |
| `paid_at` | `timestamptz` | ได้ | เวลายืนยันว่าโอนสำเร็จ |
| `failure_reason` | `text` | ได้ | เหตุผลเมื่อไม่สำเร็จ |
| `created_at` | `timestamptz` | ไม่ได้ | เวลาสร้างแถว |
| `updated_at` | `timestamptz` | ไม่ได้ | เวลาแก้ไขล่าสุด แอปต้องอัปเดตเอง |

ตัด seller_id ที่อ่านจาก order/product และ destination_snapshot ที่อ่านจากบัญชี immutable ได้ เพิ่ม provider เพื่อแยก namespace ของ provider_transfer_id

ก่อนสั่งจ่ายต้องตรวจ bank.user_id = product.seller_id; FK สองตัวแยกกันไม่ได้บังคับเจ้าของข้ามตารางนี้เอง [2]

มี pending/processing ได้หนึ่งคำสั่งต่อ order การเริ่ม attempt ใหม่ต้องล็อก order แล้วตรวจว่าไม่มีคำสั่งเดิมสำเร็จหรือยังไม่ทราบผล Timeout ไม่เท่ากับโอนล้มเหลว ถ้าเป็นคำขอเดิมใช้ idempotency key เดิมตามสัญญาของ provider

payouts ในนี้หมายถึงจ่ายให้ผู้ขาย เงินจากผู้ให้บริการรับชำระเข้าบัญชีบริษัทเป็นอีกเหตุการณ์หนึ่ง ชุดตารางนี้เป็นข้อมูลธุรกรรมของแอป ยังไม่ใช่สมุดบัญชีแยกประเภท/ระบบกระทบยอดบริษัท


## ยอดและเวลาที่คำนวณ

```text
buyer_total_minor = item_price_minor + shipping_fee_minor + buyer_fee_minor
seller_total_minor = item_price_minor + shipping_fee_minor - seller_fee_minor
inspection_deadline_at = delivered_at + inspection_hours × 1 ชั่วโมง
```

ใช้ยอดจาก agreement และเวลาส่งถึงจาก shipment ถ้ายังไม่ส่งถึง deadline เป็น NULL ตารางไม่ต้องเก็บ buyer_total, seller_total หรือ inspection_deadline_at ซ้ำ View `sure.order_amounts_and_deadline` ใน SQL แสดงค่าพวกนี้ให้แล้ว จำนวนเงินต้นทางเป็น bigint; ผลบวกใน view เป็น numeric จำนวนเต็มสตางค์เพื่อไม่ล้น bigint

ตัวอย่าง UI: สินค้า 15,000 + ส่ง 100 + buyer fee 300 → ผู้ซื้อจ่าย 15,400 บาท; seller fee 0 → ยอดตามข้อตกลงผู้ขาย 15,100 บาท ยอดโอนจริงยังอ่านจาก payouts

## กฎที่ต้องทำพร้อม API

SQL ที่แนบมีตารางและ structural constraints ส่วน workflow ต่อไปนี้ต้องทำใน transaction/บริการฝั่ง server หรือเพิ่ม trigger เฉพาะตอน implement จริง อย่าใช้ row CHECK ไป query ตารางอื่น [2]

1. ล็อก product ตอน publish/checkout และตรวจ revision, รูป 1–6 ใบ, สภาพ, ตำหนิ และรูปตำหนิ การเปลี่ยน metadata รูปต้องเพิ่ม product.revision ด้วย
2. สร้าง order + agreement + shipment พร้อมกันก่อนขอชำระ ตรึง snapshot และยอดที่ server ตรวจแล้ว
3. เปลี่ยนการจองหมดอายุเป็น cancelled ภายใต้ lock ก่อนให้คนอื่นจองใหม่ ไม่ใส่ now() ลง predicate ของ unique index และตรวจผลชำระที่ยังอาจมาภายหลัง
4. บังคับเจ้าของ product, ตัวตนบัญชีธนาคาร และ agreement ให้ immutable ผ่าน write path/สิทธิ์หรือ trigger; FK อย่างเดียวไม่ทำให้ค่าเปลี่ยนไม่ได้
5. เทียบ amount/currency/order ของผลชำระที่ตรวจสอบได้ แล้ว apply ภายใต้ order lock; ไม่เปลี่ยนสถานะจากหน้า redirect หรือสลิปเพียงอย่างเดียว
6. ยืนยันรับสินค้า ตัวจับเวลา และแจ้งปัญหาต้องใช้ order lock เดียวกันก่อนตัดสิน release ตรวจปัญหาที่ยังเปิดอยู่และผลคืนเงินด้วย
7. ก่อน payout ตรวจ release_eligible_at, applied payment ที่ยังไม่ refunded, ปัญหาค้าง และเจ้าของบัญชีปลายทาง; ใช้ idempotency กับผล/คำขอซ้ำ

Partial unique index ใช้บังคับ uniqueness เฉพาะแถวที่เข้าเงื่อนไขได้ เช่น active bank, applied payment และ pending payout [3]

## Mapping กลับไปยัง UI / DTO

ไม่ต้องสร้าง endpoint ต่อหนึ่งตาราง หน้ารายละเอียด order รับ DTO เดียวที่ประกอบจากหลายตารางได้

| ข้อมูลหน้าจอ | แหล่งใหม่ |
|---|---|
| product.photos[] | product_photos เรียง sort_order; สร้าง URL ตอนอ่าน |
| order.product_snapshot | order_agreements.product_snapshot |
| ราคาที่ตกลง ค่าส่ง ค่าบริการ | order_agreements |
| ผู้รับ ที่อยู่ ขนส่ง เลขพัสดุ ส่งถึง | order_shipments |
| เวลาครบกำหนดตรวจรับ | shipment.delivered_at + agreement.inspection_hours |
| order.issue_description | order_issues.description |
| ชื่อผู้ขายปัจจุบัน | products.seller_id → users |
| ชื่อผู้ขายตอนซื้อ | order_agreements.product_snapshot |
| สถานะชำระ / paid_at | payment ที่ applied_at มีค่า พร้อมสถานะปัจจุบัน |
| สถานะจ่ายให้ผู้ขาย | payouts; processing ยังไม่ใช่ succeeded |

## ถ้ามีฐานข้อมูลเดิมแล้ว

- Backfill รูป ข้อตกลง ผู้รับ และปัญหาลงตารางใหม่ ตรวจจำนวนแถว/ยอด/ความสัมพันธ์ก่อนเปลี่ยน read path
- ก่อนตัด seller_id ซ้ำ ตรวจว่าเจ้าของ product ตรงกับ order เดิมทุกแถวและบังคับ immutable แล้ว
- ก่อนตัด destination_snapshot เทียบกับบัญชีแถวที่ชี้อยู่ หากไม่ตรง สร้างบัญชีประวัติให้ตรงแล้วเปลี่ยน FK ก่อน
- ตัด photos[].version ได้เมื่อ storage_key ระบุ bytes เดิมได้จริงแล้วเท่านั้น
- เติม payments.applied_at จากธุรกรรมที่ตรวจแล้ว ไม่เลือกแถวแรกเมื่อมีหลายยอดสำเร็จโดยไม่ตรวจ
- เปลี่ยน API ไปอ่านใหม่และเทียบผลก่อนตัดคอลัมน์เก่า ไฟล์ SQL นี้เป็น initial DDL ไม่ใช่ migration ข้อมูลเดิม

## แหล่งอ้างอิงหลักการ

แบบตารางเป็นข้อเสนอสำหรับ Sure ตาม UI นี้ หลักทั่วไปอ้างอิง:

1. [Microsoft — Database normalization basics](https://learn.microsoft.com/en-us/previous-versions/troubleshoot/microsoft-365/microsoft-365-apps/access/database-normalization-description): ลดข้อมูลซ้ำและ dependency ที่ไม่เหมาะสม
2. [PostgreSQL — Constraints](https://www.postgresql.org/docs/18/ddl-constraints.html): PK/FK/UNIQUE/CHECK และข้อจำกัดการตรวจข้ามแถว
3. [PostgreSQL — Partial Indexes](https://www.postgresql.org/docs/18/indexes-partial.html): uniqueness เฉพาะแถวที่ตรงเงื่อนไข

## สถานะการตรวจ

ตรวจ field mapping จาก schema เดิมและ UI ปัจจุบัน รวมถึงจำนวนคอลัมน์/FK/constraints ใน DDL แล้ว ยังไม่ได้รัน PostgreSQL หรือ migration ของผู้ใช้ DDL นี้ยังไม่รวม authorization, immutability enforcement และ payment workflow ฝั่ง server
