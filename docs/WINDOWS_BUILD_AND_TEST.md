# دليل التشغيل والبناء على Windows 10 / 11 — المرحلة الأولى

نظام **DAKKANI | دكاني** مصمم كبرنامج سطح مكتب أصلي لنظام Windows باستخدام **C# / .NET 8 / WPF / SQLite**.

## المتطلبات على جهاز Windows 10
- **لتشغيل النسخة المجمعة (Portable أو Setup):** لا يحتاج تثبيت .NET لأن النشر يتم بوضع `self-contained win-x64`.
- **للبناء من الكود المصدري محلياً:** تثبيت [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
- *(اختياري لبناء ملف Setup محلياً):* تثبيت [Inno Setup 6](https://jrsoftware.org/isinfo.php).

## خطوات البناء والتشغيل على Windows 10

```powershell
# 1. استعادة الحزم
dotnet restore DAKKANI.sln

# 2. تشغيل الاختبارات
dotnet test tests/Dakkani.Tests/Dakkani.Tests.csproj -c Release

# 3. تشغيل تطبيق WPF مباشرة
dotnet run --project src/Dakkani.Wpf/Dakkani.Wpf.csproj

# 4. تصدير نسخة EXE جاهزة للتشغيل على أي جهاز Windows 10/11
dotnet publish src/Dakkani.Wpf/Dakkani.Wpf.csproj -c Release -r win-x64 --self-contained true -o publish/win-x64
```

## أين تُحفظ بيانات المحل؟
لضمان عدم فقدان البيانات عند التحديث أو إعادة التثبيت، تُحفظ قاعدة البيانات والنسخ الاحتياطية والسجلات بشكل مستقل في:

```text
%LOCALAPPDATA%\DAKKANI\
├── Data\dakkani.db          # قاعدة البيانات الدائمة (SQLite WAL)
├── Backups\                 # النسخ الاحتياطية الموثّقة
├── Logs\                    # سجل الأخطاء التقنية
├── Logos\                   # شعارات المحلات
├── ProductImages\           # صور الأصناف
└── preferences.json         # تفضيلات الواجهة (المظهر / آخر مستخدم)
```

## قائمة التحقق الإلزامية على Windows 10 (بوابة قبول المرحلة الأولى)
- [ ] فتح شاشة البداية (Splash) بسلاسة ووضوح الشعار العربي.
- [ ] إكمال معالج **الإعداد الأول** (إنشاء محل + أول حساب مدير).
- [ ] التحقق من اتجاه RTL الكامل، الخط العربي، تناسق الألوان (الأزرق الملكي)، وتبديل الوضع الليلي/النهاري.
- [ ] إغلاق البرنامج وإعادة فتحه والتأكد من بقاء البيانات وظهور شاشة تسجيل الدخول.
- [ ] تجربة خيار **تذكر اسم المستخدم** وتسجيل الدخول بكلمة مرور خاطئة ثم صحيحة.
- [ ] تجربة **قفل النظام** وفك القفل، وتغيير كلمة المرور.
- [ ] إضافة مستخدم جديد (كاشير) والتأكد من تفعيل/تعطيل الحساب وحماية آخر مدير نشط.
- [ ] تعديل إعدادات المحل وحفظها والتحقق من بقائها بعد إعادة التشغيل.
- [ ] إنشاء نسخة احتياطية، فحص سلامتها، وتجربة الاستعادة.
- [ ] تجربة **بناء Setup عبر Inno Setup أو GitHub Actions** وتثبيته وإزالته دون حذف `%LOCALAPPDATA%\DAKKANI`.

## البناء التلقائي عبر GitHub Actions
عند رفع المشروع إلى مستودع GitHub، يعمل ملف `.github/workflows/build-windows.yml` تلقائياً على `windows-latest` وينتج ملفَي:
1. `DAKKANI-Portable-win-x64.zip`
2. `DAKKANI-Setup-1.0.0.exe`
