; The installer's languages and vocabula's own texts in them (#23), included by Vocabula.iss.
;
; The languages are the interface's (Ui/LanguageManager.cs), with English first: Setup falls back to the first when it
; has no match for Windows' language.  InstallerLanguageTests checks that each one is here with every text.
;
; Inno Setup supplies the wizard's texts.  ChineseSimplified.isl is its official translation from version 7.1.1,
; unmodified, because Inno Setup 6 doesn't come with it.

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "zh_CN"; MessagesFile: "Installer\ChineseSimplified.isl"
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "he"; MessagesFile: "compiler:Languages\Hebrew.isl"

[CustomMessages]
; TermbaseFiles and TermbaseType are the interface's own strings Ft_Title (with a colon) and Ft_TypeName: change them
; together.  Arabic and Hebrew have a left-to-right mark before .ttb and .sdltb, so the dot stays in front.
en.TermbaseFiles=Termbase files:
en.OpenTtb=Open .&ttb termbases with vocabula
en.OpenSdltb=Open .&sdltb termbases with vocabula
en.TermbaseType=vocabula termbase

de.TermbaseFiles=Terminologiedatenbank-Dateien:
de.OpenTtb=.&ttb-Terminologiedatenbanken mit vocabula öffnen
de.OpenSdltb=.&sdltb-Terminologiedatenbanken mit vocabula öffnen
de.TermbaseType=vocabula-Terminologiedatenbank

es.TermbaseFiles=Archivos de base de datos terminológica:
es.OpenTtb=Abrir las bases de datos terminológicas .&ttb con vocabula
es.OpenSdltb=Abrir las bases de datos terminológicas .&sdltb con vocabula
es.TermbaseType=Base de datos terminológica de vocabula

fr.TermbaseFiles=Fichiers de base terminologique :
fr.OpenTtb=Ouvrir les bases terminologiques .&ttb avec vocabula
fr.OpenSdltb=Ouvrir les bases terminologiques .&sdltb avec vocabula
fr.TermbaseType=Base terminologique vocabula

it.TermbaseFiles=File di termbase:
it.OpenTtb=Apri i termbase .&ttb con vocabula
it.OpenSdltb=Apri i termbase .&sdltb con vocabula
it.TermbaseType=Termbase di vocabula

ja.TermbaseFiles=用語ベース ファイル:
ja.OpenTtb=.ttb 用語ベースを vocabula で開く(&T)
ja.OpenSdltb=.sdltb 用語ベースを vocabula で開く(&S)
ja.TermbaseType=vocabula 用語ベース

ko.TermbaseFiles=텀베이스 파일:
ko.OpenTtb=.ttb 텀베이스를 vocabula로 열기(&T)
ko.OpenSdltb=.sdltb 텀베이스를 vocabula로 열기(&S)
ko.TermbaseType=vocabula 텀베이스

ru.TermbaseFiles=Файлы терминологических баз:
ru.OpenTtb=Открывать терминологические базы .&ttb в vocabula
ru.OpenSdltb=Открывать терминологические базы .&sdltb в vocabula
ru.TermbaseType=Терминологическая база vocabula

zh_CN.TermbaseFiles=术语库文件：
zh_CN.OpenTtb=使用 vocabula 打开 .ttb 术语库(&T)
zh_CN.OpenSdltb=使用 vocabula 打开 .sdltb 术语库(&S)
zh_CN.TermbaseType=vocabula 术语库

ar.TermbaseFiles=ملفات قواعد المصطلحات:
ar.OpenTtb=فتح قواعد المصطلحات ‎.ttb باستخدام vocabula
ar.OpenSdltb=فتح قواعد المصطلحات ‎.sdltb باستخدام vocabula
ar.TermbaseType=قاعدة مصطلحات vocabula

he.TermbaseFiles=קובצי מאגרי מונחים:
he.OpenTtb=פתיחת מאגרי מונחים ‎.&ttb באמצעות vocabula
he.OpenSdltb=פתיחת מאגרי מונחים ‎.&sdltb באמצעות vocabula
he.TermbaseType=מאגר מונחים של vocabula
