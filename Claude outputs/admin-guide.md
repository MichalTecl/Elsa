# Bwapps – příručka správce

Návod krok za krokem: jak na čistém Windows Serveru (IIS a SQL Server jsou nainstalované) rozjet funkční instanci Bwapps
včetně scheduleru jobů, jak vydávat nové verze na GitHubu a jak je pak do instance nasazovat.

Předpokládá se základní znalost Windows Serveru (PowerShell spuštěný jako správce, Správce IIS, SQL Server Management Studio)
a GitHubu (přihlášení, repozitář, záložky *Releases* a *Actions*).

---

## Obsah

1. [Jak to celé funguje (2 minuty čtení)](#1-jak-to-celé-funguje)
2. [Vydání verze na GitHubu](#2-vydání-verze-na-githubu) – je potřeba mít aspoň jedno vydání, než začnete instalovat
3. [Příprava serveru](#3-příprava-serveru)
4. [Instalace Gateway a scheduleru](#4-instalace-gateway-a-scheduleru)
5. [Založení instance](#5-založení-instance)
6. [První přihlášení a instalace aplikací](#6-první-přihlášení-a-instalace-aplikací)
7. [Kontrola scheduleru jobů](#7-kontrola-scheduleru-jobů)
8. [Aktualizace](#8-aktualizace)
9. [Další instance na stejném serveru](#9-další-instance-na-stejném-serveru)
10. [Provoz – kde co je](#10-provoz--kde-co-je)
11. [Řešení problémů](#11-řešení-problémů)
12. [Odinstalace instance](#12-odinstalace-instance)

---

## 1. Jak to celé funguje

```
GitHub (repozitář MichalTecl/Bwapp)                     Server
┌─────────────────────────────────────┐                 ┌──────────────────────────────────────────────────────────┐
│ tag v1.0.0  ──► workflow "release"  │                 │ C:\Bwapps\                                               │
│                                     │                 │   _gateway\    Gateway + scheduler (z Bwapps.Server zip) │
│ Release v1.0.0                      │  ručně (1×)     │   tools\       instalační skripty                        │
│  ├ Bwapps.Server-1.0.0.zip  ────────┼────────────────►│   _packages\   aplikace, každá verze zvlášť              │
│  ├ Shell-1.0.0.bwapp.zip            │                 │   honza\       instance (nastavení, logy)                │
│  ├ Users-1.0.0.bwapp.zip            │  stahuje sama   │                                                          │
│  ├ Config-1.0.0.bwapp.zip   ────────┼────────────────►│ IIS site + app pool "Bwapps_honza"  → Gateway → aplikace │
│  ├ Jobs-1.0.0.bwapp.zip             │  (Správa apl.)  │ Windows služba "BwappsScheduler_honza" → joby            │
│  ├ Mailer-1.0.0.bwapp.zip           │                 │ SQL Server: databáze instance                            │
│  └ Hello-1.0.0.bwapp.zip            │                 └──────────────────────────────────────────────────────────┘
└─────────────────────────────────────┘
```

- **Vydání verze** = vytvoříte na GitHubu tag (např. `v1.0.0`). GitHub sám (workflow *release*) zbuilduje všechny aplikace
  a připojí k vydání (*Release*) balíčky.
- **Balíček serveru** `Bwapps.Server-X.Y.Z.zip` obsahuje **Gateway** (webový vstupní bod v IIS) a **scheduler** (Windows služba,
  která spouští joby). Ten na server nahráváte **ručně** – jednou při instalaci a pak jen když vyjde nová verze Gateway.
- **Balíčky aplikací** `*.bwapp.zip` (Shell, Users, Config, Jobs, Mailer, …) na server **nenahráváte**. Instaluje a aktualizuje
  je **Správa aplikací** přímo v prohlížeči (`/_bwapps/manage/`) – sama si je stáhne z GitHubu.
- **Instance** = jedna firma / jedno prostředí: vlastní webová adresa, vlastní IIS site a app pool, vlastní databáze,
  vlastní služba scheduleru. Na jednom serveru jich může být víc; Gateway a balíčky aplikací sdílejí.

---

## 2. Vydání verze na GitHubu

Instalace serveru potřebuje aspoň jedno vydání (Release) s balíčky. Pokud už na stránce
<https://github.com/MichalTecl/Bwapp/releases> nějaké je, můžete tuhle kapitolu teď přeskočit a vrátit se k ní, až budete
vydávat další verzi.

### 2.1 Jednou na začátku: zkontrolujte nastavení repozitáře

1. Na GitHubu otevřete repozitář → **Settings** → **Actions** → **General**.
2. *Actions permissions*: musí být povolené (např. **Allow all actions and reusable workflows**).
3. *Workflow permissions*: workflow si o právo zápisu říká sám, ale pokud je na úrovni organizace omezené,
   zvolte **Read and write permissions** a uložte (**Save**).
4. V repozitáři musí být soubor `.github/workflows/release.yml` ve větvi `main` (je tam).

### 2.2 Číslo verze

- Tvar **`vMAJOR.MINOR.PATCH`**, např. `v1.0.0`, `v1.0.1`, `v1.1.0`. Číslo musí být vždy vyšší než minulé.
  - opravy chyb → zvyšte poslední číslo (`v1.0.0` → `v1.0.1`),
  - nové funkce → prostřední (`v1.0.1` → `v1.1.0`),
  - velké / nekompatibilní změny → první (`v1.1.0` → `v2.0.0`).
- **Předběžná verze** (na zkoušku) má za číslem pomlčku: `v1.1.0-rc.1`, `v1.1.0-rc.2`. Správa aplikací ji nabídne jen tomu,
  kdo si v dialogu zapne „Zobrazit předběžné verze“.
- Jeden tag = **všechny aplikace z repozitáře dostanou stejné číslo verze**. Aplikace, která se nezměnila, se v instanci
  aktualizovat nemusí.
- Číslo `<Version>` v `Directory.Build.props` se na vydání nepoužívá (je jen pro lokální vývoj) – verzi určuje tag.

### 2.3 Vydání – postup

1. **Všechny změny musí být commitnuté a pushnuté do větve `main`** (ve Visual Studiu: okno *Git Changes* → *Commit All* →
   *Push*). Před vydáním si ověřte, že řešení jde zbuildovat a testy procházejí (*Test* → *Run All Tests*).
2. Vytvořte tag – vyberte **jeden** z těchto způsobů:

   **A) Na webu GitHubu (nejjednodušší)**
   1. Repozitář → vpravo **Releases** → **Draft a new release**.
   2. **Choose a tag** → napište nový tag, např. `v1.0.0` → klikněte **Create new tag: v1.0.0 on publish**.
      *Target* nechte `main`.
   3. *Release title*: `v1.0.0`. Tlačítkem **Generate release notes** se doplní seznam změn (můžete ho upravit –
      správci ho pak uvidí u verze ve Správě aplikací).
   4. U předběžné verze zaškrtněte **Set as a pre-release**.
   5. **Publish release**.

   **B) Z příkazové řádky** (v adresáři repozitáře, po pushnutí změn):
   ```powershell
   git tag v1.0.0
   git push origin v1.0.0
   ```
   Release se pak založí sám i s poznámkami.

3. Otevřete záložku **Actions** v repozitáři. Běží workflow **release** (žlutá ikona). Trvá zhruba 5–10 minut:
   spustí testy, zbuilduje aplikace a server a nahraje balíčky.
4. Hotovo, když je ikona **zelená**. Na stránce **Releases** pak u verze v části **Assets** uvidíte:
   - `Bwapps.Server-1.0.0.zip` (+ `.sha256`),
   - `Shell-1.0.0.bwapp.zip`, `Users-1.0.0.bwapp.zip`, `Config-1.0.0.bwapp.zip`, `Jobs-1.0.0.bwapp.zip`,
     `Mailer-1.0.0.bwapp.zip`, `Hello-1.0.0.bwapp.zip` (+ `.sha256`).

   Od této chvíle Správa aplikací ve všech instancích novou verzi nabízí.

### 2.4 Když workflow selže (červená ikona)

1. Klikněte na běh → na krok s červeným křížkem → přečtěte chybu (nejčastěji neprocházející test nebo chyba kompilace).
2. Opravte, commitněte a pushněte do `main`.
3. **Vydejte další číslo verze** (`v1.0.1`). Neúspěšné vydání nechte být, nebo ho na stránce Releases smažte
   (u releasu **…** → **Delete**) a smažte i tag (**Tags** → tag → **…** → **Delete**). Stejné číslo verze znovu nepoužívejte –
   instance, které už si balíček stáhly, by měly jinou verzi pod stejným číslem.

### 2.5 Lokální zkouška balíčků (nepovinné)

Ve Visual Studiu → *View* → *Terminal* (PowerShell), v kořeni repozitáře:
```powershell
.\tools\Build-Release.ps1 -Version 0.0.1-test
```
Balíčky se vytvoří do složky `dist\` (ta se do gitu neukládá). Hodí se ke kontrole, že vše jde zabalit, ještě před tagem.

### 2.6 Nová aplikace ve vydání

Které aplikace se balí, určuje soubor **`bwapps-packages.json`** v kořeni repozitáře. Nová aplikace = nový záznam
(`appKey`, cesta k projektu, jméno `.exe`, název, limit paměti). Postup pro vývojáře je v `docs/app-requirements.md`, kap. 11.

---

## 3. Příprava serveru

Vše v této kapitole se dělá **jednou na server**. Příkazy spouštějte v **PowerShellu jako správce**
(Start → napište *PowerShell* → pravým tlačítkem → *Spustit jako správce*).

### 3.1 Funkce IIS

```powershell
Install-WindowsFeature Web-Server, Web-AppInit, Web-Mgmt-Console, Web-Scripting-Tools
```

- `Web-AppInit` (*Application Initialization*) – Gateway se spustí hned se serverem, ne až s prvním návštěvníkem.
- `Web-Scripting-Tools` – PowerShell modul `WebAdministration`, který používají instalační skripty.

Výsledek musí mít `Success = True`. Pokud hlásí, že je potřeba restart, restartujte server.

### 3.2 .NET 10 – Hosting Bundle

1. Otevřete <https://dotnet.microsoft.com/download/dotnet/10.0>.
2. V sekci **ASP.NET Core Runtime 10.0.x** → řádek **Windows** → **Hosting Bundle** – stáhněte a nainstalujte.
   (Musí se instalovat **až po IIS** – doplní do IIS modul pro .NET.)
3. Po instalaci restartujte IIS:
   ```powershell
   net stop was /y
   net start w3svc
   ```
4. Kontrola:
   ```powershell
   dotnet --list-runtimes
   ```
   Ve výpisu musí být `Microsoft.AspNetCore.App 10.0.x` a `Microsoft.NETCore.App 10.0.x`.

### 3.3 SQL Server

- Předpokládá se SQL Server **na stejném serveru** s **Windows ověřováním** (výchozí instalace).
- Účet, pod kterým instalujete, musí být na SQL Serveru **sysadmin** (kontrola v SSMS: *Security* → *Logins* → váš účet →
  *Server Roles* → `sysadmin` zaškrtnuté). Instalační skript s ním založí databázi a přístupy.
- Databázi **nezakládejte** ručně – udělá to skript v kapitole 5.

> SQL Server na **jiném** stroji: použijte v connection stringu SQL login (`User ID=…;Password=…`) místo
> `Integrated Security=true`, databázi a login založte ručně (login potřebuje `db_owner`) a skript v kap. 5 spusťte
> **bez** přepínače `-GrantDatabase`.

### 3.4 Síť a DNS

- **Příchozí**: port 80 (a 443 pro HTTPS) ve firewallu Windows – IIS si ho při instalaci obvykle povolí sám.
- **Odchozí HTTPS** ze serveru na `github.com`, `api.github.com` a `*.githubusercontent.com` – odtud si Správa aplikací
  stahuje balíčky. Pokud server stojí za firemním proxy/firewallem, nechte tyto adresy povolit.
- **DNS**: adresa instance (např. `honza.firma.cz`) musí ukazovat na server. Na zkoušku stačí na počítači, ze kterého
  se připojujete, záznam v `C:\Windows\System32\drivers\etc\hosts` (např. `10.0.0.15  honza.firma.cz`);
  na samotném serveru `127.0.0.1  honza.firma.cz`.

### 3.5 Výchozí web IIS

IIS po instalaci obsahuje **Default Web Site** na portu 80. Bwapps má vlastní site s názvem hostitele, takže spolu fungují.
Pokud ale Default Web Site nepotřebujete, vypněte ho – předejdete nedorozuměním (otevření serveru přes IP adresu by
ukázalo stránku IIS, ne Bwapps):

```powershell
Import-Module WebAdministration
Stop-Website 'Default Web Site'
Set-ItemProperty 'IIS:\Sites\Default Web Site' -Name serverAutoStart -Value $false
```

### 3.6 Spouštění skriptů

Na Windows Serveru je výchozí politika `RemoteSigned` – stačí. Ověření:
```powershell
Get-ExecutionPolicy          # očekáváno: RemoteSigned
```
Pokud vrací `Restricted`: `Set-ExecutionPolicy RemoteSigned -Scope LocalMachine`.

---

## 4. Instalace Gateway a scheduleru

1. Na stránce <https://github.com/MichalTecl/Bwapp/releases> u nejnovější verze rozbalte **Assets** a stáhněte
   **`Bwapps.Server-X.Y.Z.zip`** (u neveřejného repozitáře musíte být v prohlížeči přihlášení na GitHub).
2. Zkopírujte ho na server, např. do `C:\Install\`.
3. V PowerShellu jako správce (verzi `1.0.0` nahraďte svou):
   ```powershell
   cd C:\Install
   Unblock-File .\Bwapps.Server-1.0.0.zip
   Expand-Archive .\Bwapps.Server-1.0.0.zip -DestinationPath .\Bwapps.Server-1.0.0
   .\Bwapps.Server-1.0.0\tools\Update-BwappsServer.ps1 -Package .\Bwapps.Server-1.0.0.zip
   ```
4. Kontrola – musí existovat:
   - `C:\Bwapps\_gateway\Bwapps.Gateway.dll`
   - `C:\Bwapps\_gateway\Bwapps.Scheduler.exe`
   - `C:\Bwapps\tools\New-BwappsInstance.ps1`

Rozbalenou složku `C:\Install\Bwapps.Server-1.0.0` pak můžete smazat. Dál se používají skripty z `C:\Bwapps\tools`.

---

## 5. Založení instance

### 5.1 Rozmyslete si hodnoty

| Co | Příklad | Poznámka |
|---|---|---|
| Klíč instance | `honza` | malá písmena, číslice, `-`, `_`; z něj vznikne adresář `C:\Bwapps\honza`, app pool `Bwapps_honza`, služba `BwappsScheduler_honza` |
| Zobrazovaný název | `Cukrárna Honza` | v liště a v e-mailech |
| Adresa (host) | `honza.firma.cz` | může jich být víc, oddělené čárkou |
| Databáze | `Bwapps_Honza` | založí ji skript |
| E-mail administrátora | `admin@firma.cz` | první uživatel se všemi právy |
| Dočasné heslo | `Docasne123` | po prvním přihlášení se musí změnit |

### 5.2 Spuštění skriptu

V PowerShellu jako správce (vše na jednom řádku nebo s `` ` `` na konci řádků, jak je uvedeno):

```powershell
cd C:\Bwapps\tools
.\New-BwappsInstance.ps1 -InstanceKey honza -DisplayName "Cukrárna Honza" `
    -HostName honza.firma.cz `
    -ConnectionString "Server=.;Database=Bwapps_Honza;Integrated Security=true;TrustServerCertificate=true" `
    -AdminEmail admin@firma.cz -AdminPassword "Docasne123" `
    -ShellApp Shell -GrantDatabase
```

Skript (lze ho bezpečně spustit znovu – nic nepřepíše, jen srovná nastavení):
- založí `C:\Bwapps\honza\` a v něm `_instance.json` (připojení k DB, vygenerované klíče, údaje prvního admina),
- založí app pool `Bwapps_honza` (vždy běží, recyklace jednou denně ve 3:00) a site `Bwapps_honza` s vazbou na zadanou adresu,
- založí Windows službu **`BwappsScheduler_honza`** (scheduler jobů) pod vlastním účtem `NT SERVICE\BwappsScheduler_honza`,
- nastaví oprávnění na adresáře,
- díky `-GrantDatabase` založí databázi a dá do ní přístup účtu app poolu i účtu scheduleru.

**HTTPS** (doporučeno pro ostrý provoz): certifikát naimportujte do úložiště *Local Computer → Personal* (`certlm.msc`),
zjistěte jeho kryptografický otisk (*Thumbprint*) a přidejte do příkazu parametr
`-CertificateThumbprint 0123ABCD…`. Site pak poslouchá na 443.

### 5.3 Spuštění

```powershell
Restart-WebAppPool Bwapps_honza
Start-Service BwappsScheduler_honza
```

### 5.4 Kontrola

1. V prohlížeči otevřete `http://honza.firma.cz/_bwapps/health` → musí se zobrazit `{"status":"healthy", …}`.
2. Při prvním startu Gateway v databázi založí tabulky a administrátora. Pokud něco nejde, podívejte se do logu
   `C:\Bwapps\honza\_logs\_gateway\Frontend\<datum>.log` (viz kap. 11).

---

## 6. První přihlášení a instalace aplikací

### 6.1 Přihlášení

1. Otevřete `http://honza.firma.cz/_bwapps/login` a přihlaste se e-mailem a dočasným heslem z kap. 5.
2. Systém vás vyzve ke změně hesla – zvolte nové.
3. **Bezpečnost:** otevřete `C:\Bwapps\honza\_instance.json` (Poznámkový blok spuštěný jako správce) a **smažte celou sekci
   `"bootstrap": { … }`** (je v ní dočasné heslo). Pozor na čárku za předchozí položkou, ať zůstane platný JSON.

Úvodní stránka zatím nic neukáže – aplikace ještě nejsou nainstalované. Pokračujte do Správy aplikací.

### 6.2 Zdroj balíčků (repozitář na GitHubu)

1. Otevřete `http://honza.firma.cz/_bwapps/manage/` → záložka **Zdroje** → **Přidat zdroj**.
2. Repozitář: `MichalTecl/Bwapp` → uložit.
3. **Neveřejný repozitář** potřebuje token (veřejný ne):
   1. Na GitHubu vpravo nahoře profilový obrázek → **Settings** → úplně dole **Developer settings** →
      **Personal access tokens** → **Fine-grained tokens** → **Generate new token**.
   2. *Token name*: např. `Bwapps server honza`; *Expiration*: podle firemních pravidel (po vypršení je potřeba vložit nový).
   3. *Resource owner*: vlastník repozitáře; *Repository access*: **Only select repositories** → `Bwapp`.
   4. *Permissions* → *Repository permissions* → **Contents: Read-only** (Metadata: Read-only se doplní samo). Nic dalšího.
   5. **Generate token** a token zkopírujte (zobrazí se jen jednou).
   6. Ve Správě aplikací u zdroje **Token…** → vložte → **Uložit token**. Token se uloží jako tajná hodnota konfigurace
      a už se v UI ani v API nikde nezobrazí.
4. **Otestovat** – musí ohlásit nalezené balíčky. Chyby viz kap. 11.

### 6.3 Instalace aplikací

1. Záložka **Aplikace** → **Přidat aplikaci**. Zobrazí se aplikace dostupné ve zdroji.
2. U aplikace **Shell** → **Vybrat verzi…** → vyberte nejnovější → **Přidat do dávky**.
3. Totéž pro **Users**, **Config**, **Jobs** a **Mailer** (**Hello** je ukázková aplikace – instalovat ji nemusíte).
4. Záložka **Dávka změn**: v seznamu je pět instalací.
   1. **Zkontrolovat** – stáhne balíčky a ověří je. Výsledek musí být bez chyb.
   2. **Spustit dávku…** → přečtěte upozornění, zaškrtněte **Rozumím a chci dávku spustit** → **Spustit dávku**.
   3. Sledujte kroky. Instance je během toho v **režimu údržby** (ostatní uživatelé vidí stránku „Probíhá údržba“).
   4. Po úspěchu se dávka přepne na „Nasazení proběhlo“. **Údržba se sama neukončí.**
5. **Vyzkoušejte** systém: otevřete `http://honza.firma.cz/` – měla by se zobrazit úvodní stránka s widgety
   (Administrace, Joby). Zkuste otevřít Uživatele, Konfiguraci, Joby.
6. Nahoře na každé stránce je **oranžový pruh „Režim údržby“** → **Ukončit údržbu** → potvrdit. Teprve teď se do systému
   dostanou i ostatní uživatelé.

### 6.4 Uživatelé

- Další uživatele pozvete v **Uživatelé a role** (`/users/`). Dočasné heslo je v pozvánce ve **Frontě e-mailů** (`/mailer/`) –
  odesílání e-mailů zatím není hotové, heslo předejte uživateli jinou cestou.
- Další administrátor (člen kořenové role) jde nastavit jen v databázi: v SSMS otevřete `C:\Bwapps\tools\Make-Admin.sql`,
  nahoře upravte e-mail a dočasné heslo a spusťte ho nad databází instance.

---

## 7. Kontrola scheduleru jobů

1. Otevřete **Joby** (`http://honza.firma.cz/jobs/`).
2. Nahoře **nesmí** být červený pruh „Scheduler neběží“. Pokud je:
   ```powershell
   Get-Service BwappsScheduler_honza          # Status musí být Running
   Start-Service BwappsScheduler_honza
   ```
   a podívejte se do `C:\Bwapps\honza\_logs\_scheduler\Jobs\<datum>.log` a do *Prohlížeče událostí* (*Windows Logs* →
   *Application*), viz kap. 11.
3. Joby deklarují aplikace samy. Pokud jste nainstalovali **Hello**, uvidíte job **Pozdrav z jobu** – tlačítkem **Spustit**
   ho vyzkoušíte; do pár sekund se v časové ose objeví zelený sloupeček.
4. Plán jobu (interval / denní okno / okno, kdy se nespouští / parametry) změníte ikonou tužky u řádku.
   Podrobnosti v `docs/scheduler.md`.

---

## 8. Aktualizace

### 8.1 Aplikace (běžná aktualizace)

Bez přístupu na server, jen v prohlížeči:

1. **Před aktualizací udělejte zálohu databáze** (SSMS → databáze → *Tasks* → *Back Up…*). Návrat ke starší verzi aplikace
   vrací jen programy, ne změny v databázi.
2. `/_bwapps/manage/` → **Aplikace** → u aplikace **Změnit verzi…** → vyberte verzi → **Přidat do dávky**.
   (Novější verze ukazuje sloupec verzí jako „dostupná X.Y.Z“; tlačítkem **Obnovit ze zdroje** se seznam načte znovu.)
   Takhle lze do jedné dávky přidat víc aplikací.
3. **Dávka změn** → **Zkontrolovat** → **Spustit dávku…** → **Rozumím** → **Spustit dávku**.
4. Vyzkoušejte aplikace → **Ukončit údržbu**.

**Když se něco pokazí:** v Dávce změn jsou tlačítka **Zkusit znovu** (po opravě problému) a **Vrátit změny** (vrátí aplikace
na verze před dávkou). V záložce **Historie** jde vrátit i poslední uzavřenou dávku. Během nasazení dávka počká, až doběhnou
právě běžící joby.

### 8.2 Gateway a scheduler (balíček serveru)

Dělá se, jen když nové vydání obsahuje změny Gateway / scheduleru (uvedeno v poznámkách k vydání), nebo když kontrola dávky
ohlásí, že aplikace vyžaduje novější Gateway. Způsobí **krátký výpadek všech instancí na serveru** (cca 1 minuta) –
dělejte mimo pracovní dobu.

1. Stáhněte `Bwapps.Server-X.Y.Z.zip` z Releases do `C:\Install\`.
2. PowerShell jako správce:
   ```powershell
   C:\Bwapps\tools\Update-BwappsServer.ps1 -Package C:\Install\Bwapps.Server-1.1.0.zip
   ```
   Skript zastaví všechny app pooly `Bwapps_*` a služby `BwappsScheduler_*` (běžící joby dostanou 30 s na dokončení),
   vymění soubory v `C:\Bwapps\_gateway` a `C:\Bwapps\tools` a vše znovu spustí.
3. Kontrola: `http://honza.firma.cz/_bwapps/health` a stránka Joby bez červeného pruhu.

---

## 9. Další instance na stejném serveru

Kapitoly 3 a 4 se už neopakují. Stačí kapitola 5 s jiným klíčem, názvem, adresou a databází, pak kapitola 6.
Balíčky aplikací se v `C:\Bwapps\_packages` sdílejí – podruhé se už nestahují.

---

## 10. Provoz – kde co je

```
C:\Bwapps\
  _gateway\                    Gateway + scheduler (balíček serveru)
  _packages\{App}\{verze}\     nainstalované verze aplikací (staré se nemažou – návrat je okamžitý)
  tools\                       skripty správce
  honza\
    _instance.json             připojení k DB a klíče – TAJNÉ, čtou ho jen app pool, scheduler a správci
    _Apps\{App}.json           které aplikace a verze jsou nasazené (mění Správa aplikací)
    _logs\
      _gateway\Frontend\       log Gateway (přihlašování, Správa aplikací, start aplikací)
      _scheduler\Jobs\         log scheduleru
      _deploy\                 průběh dávek změn
      {App}\Frontend\          log aplikace (všechny požadavky s e-mailem uživatele, chyby)
      {App}\Jobs\              log jobů aplikace
      {App}\console-*.log      výstup procesu aplikace
      {App}\job-console-*.log  výstup procesů jobů
      {App}\Communication\     komunikace s cizími systémy
      {App}\Deadlocks\         diagnostika deadlocků databáze
    _state\                    interní stav (manifesty, snímky před dávkou)
    _maintenance.json          existuje = instance je v režimu údržby
```

- **Logy** jsou vidět i v prohlížeči: Správa aplikací → klikněte na řádek aplikace → vpravo v detailu sekce **Log**
  (vyberte log aplikace / jobů / konzole → **Načíst konec logu**).
- **Zálohy**: databázi zálohujte běžnými prostředky SQL Serveru (plán údržby). Ze souborů stačí zálohovat
  `C:\Bwapps\honza\_instance.json` a `C:\Bwapps\honza\_Apps\` – zbytek jde obnovit z GitHubu.
- **Restart instance**: `Restart-WebAppPool Bwapps_honza` (uživatelé se nemusí znovu přihlašovat).
- **Režim údržby ručně**: Správa aplikací → **Zapnout údržbu** (např. při práci na databázi). Vypíná se tlačítkem v liště.

---

## 11. Řešení problémů

| Příznak | Příčina | Řešení |
|---|---|---|
| Skript hlásí *„cannot be loaded… not digitally signed“* | soubor stažený z internetu je zablokovaný | `Unblock-File` na stažený zip (kap. 4) a znovu rozbalit; případně `Unblock-File C:\Bwapps\tools\*` |
| *„Spusť skript jako správce.“* | PowerShell není spuštěný jako správce | znovu, přes *Spustit jako správce* |
| Prohlížeč: **HTTP 500.19** | chybí .NET Hosting Bundle (modul `AspNetCoreModuleV2`) | kap. 3.2, pak `net stop was /y` a `net start w3svc` |
| Prohlížeč: **HTTP 500.30 / 500.31** | Gateway se nespustila | *Prohlížeč událostí* → *Windows Logs* → *Application* (zdroj *IIS AspNetCore Module V2*) a log `_logs\_gateway` |
| v logu *„BWAPPS_INSTANCE_DIR is not set“* | app pool nemá proměnnou prostředí | spustit znovu `New-BwappsInstance.ps1` se stejnými parametry |
| v logu *„Login failed for user 'IIS APPPOOL\Bwapps_honza'“* | účet app poolu nemá přístup do DB | `C:\Bwapps\tools\Add-BwappsScheduler.ps1 -InstanceKey honza -GrantDatabase`, pak `Restart-WebAppPool Bwapps_honza` |
| Joby: *„Scheduler neběží“*, v logu scheduleru *„Login failed for user 'NT SERVICE\BwappsScheduler_honza'“* | účet scheduleru nemá přístup do DB | totéž `Add-BwappsScheduler.ps1 … -GrantDatabase` |
| Služba scheduleru se nespustí | chybí `Bwapps.Scheduler.exe` nebo práva | kap. 4; `Add-BwappsScheduler.ps1 -InstanceKey honza` (srovná službu i práva); *Prohlížeč událostí* → *Application* / *System* |
| Otevření adresy ukáže výchozí stránku IIS | požadavek nepřišel s adresou instance (IP, `localhost`) | používejte adresu z `-HostName`; kap. 3.4 a 3.5 |
| Zdroj: *„Repozitář neexistuje nebo k němu token nemá přístup“* | překlep v `vlastník/název`, chybí token nebo nemá přístup k repozitáři | kap. 6.2 – token musí mít repozitář vybraný a *Contents: Read-only* |
| Zdroj: *„Neplatný token“* | token vypršel / byl smazán | vytvořit nový a vložit přes **Token…** |
| Zdroj: *„Vyčerpaný limit dotazů GitHubu“* | bez tokenu je limit 60 dotazů za hodinu | nastavit token (i u veřejného repozitáře), nebo počkat |
| Zdroj: *„GitHub není dostupný“* | server se nedostane na internet | kap. 3.4 – odchozí HTTPS na GitHub |
| Ve zdroji není nová verze | workflow ještě běží / selhal, nebo je to předběžná verze | GitHub → *Actions*; v dialogu verzí **Obnovit ze zdroje** / „Zobrazit předběžné verze“ |
| Dávka skončila **chybou** | aplikace nenaběhla, chybí balíček… | text chyby je u kroku; **Zkusit znovu** nebo **Vrátit změny**; detail v `_logs\_deploy` a v logu aplikace |
| Uživatelé vidí „Probíhá údržba“ | údržba nebyla ukončena | oranžový pruh → **Ukončit údržbu** |
| Zapomenuté heslo | – | jiný administrátor: **Uživatelé a role** → uživatel → reset hesla. Není-li žádný přihlášený administrátor: `C:\Bwapps\tools\Make-Admin.sql` v SSMS nad databází instance s **novým** e-mailem (založí nového administrátora s dočasným heslem) a přes něj heslo resetovat |

---

## 12. Odinstalace instance

```powershell
Import-Module WebAdministration
C:\Bwapps\tools\Add-BwappsScheduler.ps1 -InstanceKey honza -Uninstall   # služba scheduleru
Remove-Website Bwapps_honza
Remove-WebAppPool Bwapps_honza
Remove-Item C:\Bwapps\honza -Recurse -Force                              # nastavení a logy
```

Databázi `Bwapps_Honza` smažte v SSMS (předtím ji zazálohujte). `C:\Bwapps\_gateway` a `_packages` nechte, pokud na serveru
běží jiné instance.
