#  Intune Onboarding Wizard

Ett verktyg för att förenkla onboarding av Windows-enheter till Microsoft Intune och Entra ID.

##  Funktioner

- Förstudie av dator (join-status, MDM, admin-rättigheter)
- Två onboarding-alternativ:
  - Alternativ 1: Intune/MDM enrollment (utan wipe)
  - Alternativ 2: Entra ID Join (ändrar inloggning till jobbkonto)
- Tydlig loggning för användare
- Säkerhetskontroller (förhindrar fel onboarding)
- Stöd för:
  - Lokalt konto
  - Microsoft-konto
  - Jobbkonto

##  Användningsområden

- Migrering till Intune
- Nya enheter
- Befintliga enheter utan hantering

##  Teknik

- .NET 8
- WPF
- Windows APIs (dsregcmd, registry, DISM, PowerShell)

##  Viktigt

- Alternativ 1 påverkar inte användarens data
- Alternativ 2 kan skapa ny användarprofil
- Ingen wipe sker automatiskt



Skapad av
Mousa El-Mir
