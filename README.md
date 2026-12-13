<div dir="rtl">

# سَمايا · Samaia

مشغّل صوتيات لويندوز، عربي من الأساس، يعمل دون إنترنت ودون أي تتبّع، ويُحدِّث نفسه بنقرة.

**[⬇ تحميل المثبّت](https://github.com/amirsakrGH/Samaia/releases/latest/download/Samaia-Setup-x64.exe)** · [النسخة المحمولة (ZIP)](https://github.com/amirsakrGH/Samaia/releases/latest/download/Samaia-win-x64.zip) · [صفحة البرنامج](https://amirsakrGH.github.io/Samaia/) · [كل الإصدارات](https://github.com/amirsakrGH/Samaia/releases)

## المزايا

- **واجهة عربية من اليمين لليسار** مع الإنجليزية، وبحث يفهم التشكيل والهمزات.
- **مكتبة** تفحص مجلداتك، وقوائم تشغيل، وسجل استماع، وعلامات مرجعية بملاحظات.
- **استئناف تلقائي** للملفات الطويلة (دروس، كتب صوتية، تلاوات) من حيث توقفت.
- **تكرار مقطع A–B**، وسرعة من 0.5× إلى 2.5× دون تغيير طبقة الصوت، ومعادل 10 نطاقات، ومؤقت نوم.
- **كلمات متزامنة** من ملفات `.lrc`، و**وضع العرض** (F11): غلاف كبير وكلمات في منتصف الشاشة.
- **مشغّل مصغّر** و**جزيرة عائمة**، وأزرار الوسائط في لوحة المفاتيح وويندوز.
- **أربعة مظاهر:** داكن، فاتح، زجاجي، و«السكون والقُرّاء».
- يدعم MP3 وFLAC وWAV وOGG وOpus وM4A/AAC وWMA.

## التشغيل

1. حمّل `Samaia-Setup-x64.exe` من [أحدث إصدار](https://github.com/amirsakrGH/Samaia/releases/latest) وشغّله. يُثبَّت لحسابك فقط، دون صلاحيات مدير.
2. عند صدور إصدار جديد يظهر تنبيه صغير أعلى النافذة، و«تحديث الآن» يثبّته ويعيد فتح البرنامج.

تفضّل عدم التثبيت؟ حمّل `Samaia-win-x64.zip`، فكّ الضغط في أي مجلد وشغّل `Samaia.exe`. النسخة المحمولة تنبّهك أيضًا بالتحديثات لكنها تفتح صفحة التحميل بدل التحديث التلقائي.

الخصوصية: الاتصال الوحيد بالإنترنت هو سؤال GitHub عن أحدث إصدار عند التشغيل ومرة يوميًا، دون إرسال أي بيانات عنك. يمكنك إيقافه من الإعدادات ← عام ← التحديثات.

المتطلبات: ويندوز 10 (إصدار 2004) أو أحدث، 64 بت.
ويندوز قد يعرض تحذير SmartScreen لأن البرنامج غير موقّع رقميًا: اختر «مزيد من المعلومات» ثم «تشغيل على أي حال».

## البناء من المصدر

يحتاج .NET 10 SDK. التفاصيل في [`docs/SETUP.md`](docs/SETUP.md).

</div>

```powershell
dotnet build
dotnet publish src/Samaia.App -p:PublishProfile=win-x64
```

<div dir="rtl">

## الرخصة

سَمايا مرخّص بموجب **[CC BY-NC 4.0](LICENSE)**: يمكنك مشاركته وتعديله **لأغراض غير تجارية فقط**،
بشرط أن تذكر أن نسختك معدّلة وتضع رابط هذا المستودع. التفاصيل وصيغة التنويه في [`NOTICE.md`](NOTICE.md).
المكتبات المضمّنة تحتفظ برخصها الخاصة: [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).

</div>

---

**Samaia** is an offline, Arabic-first audio player for Windows. Free to share and modify for **non-commercial** use
under [CC BY-NC 4.0](LICENSE); modified versions must say so and link back to this repository ([NOTICE.md](NOTICE.md)).
