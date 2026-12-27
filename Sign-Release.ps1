# SPDX-License-Identifier: GPL-3.0-only
# Generates local release notes with detached, verifiable installer metadata. No upload.
[CmdletBinding()]
param([switch]$Preview)
$ErrorActionPreference='Stop'
[xml]$project=Get-Content (Join-Path $PSScriptRoot 'src/ServiceCenter/ServiceCenter.csproj') -Raw
$version=[string]$project.Project.PropertyGroup.Version
if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid version'}
$dir=Join-Path $PSScriptRoot 'artifacts'
$exe=Get-Item -LiteralPath (Join-Path $dir "ServiceCenter-Setup-$version.exe")
$source=Get-Item -LiteralPath (Join-Path $dir "ServiceCenter-Source-$version.zip")
$identity=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src/ServiceCenter/Updates/ReleaseIdentity.cs') -Raw
function Get-ReleaseField([string]$Field){
    if($identity -notmatch ('const string '+$Field+'="([^"]+)";')){throw "Missing $Field"}
    return $Matches[1]
}
if([Diagnostics.FileVersionInfo]::GetVersionInfo($exe.FullName).ProductVersion.Trim() -notmatch ('^'+[regex]::Escape($version)+'(?:\.0)?$')){throw 'Unexpected installer version'}
$key=[Security.Cryptography.CngKey]::Open('ServiceCenter.Release.1',[Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider)
$rsa=[Security.Cryptography.RSACng]::new($key)
try{
    if([Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo()) -cne (Get-ReleaseField PublicKey)){throw 'Signing key does not match application'}
    $ru=Get-ReleaseField Russian
    $uk=Get-ReleaseField Ukrainian
    $hash=(Get-FileHash -LiteralPath $exe.FullName).Hash
    $zipHash=(Get-FileHash -LiteralPath $source.FullName).Hash
    $json=[ordered]@{Number=$version;Preview=[bool]$Preview;Size=$exe.Length;Sha256=$hash;Ru=$ru;Uk=$uk}|ConvertTo-Json -Compress
    $bytes=[Text.Encoding]::UTF8.GetBytes($json)
    $signature=$rsa.SignData($bytes,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $packet=[Convert]::ToBase64String($bytes)+'.'+[Convert]::ToBase64String($signature)
    $packet|Set-Content (Join-Path $dir "$version.signed") -Encoding utf8NoBOM -NoNewline
    [xml]$sender=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src/ServiceCenter.SpeechSender/ServiceCenter.SpeechSender.csproj') -Raw
    $speechVersion=[string]$sender.Project.PropertyGroup.Version
    $speech=Get-Item -LiteralPath (Join-Path $dir "ServiceCenter-SpeechSender-$speechVersion.zip") -ErrorAction SilentlyContinue
    $catalog=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src/ServiceCenter/Components/ComponentFiles.cs') -Raw
    if($catalog.Contains("/download/v$speechVersion/ServiceCenter-SpeechSender-")){
        if(!$speech -or !$catalog.Contains("/download/v$speechVersion/$($speech.Name)") -or !$catalog.Contains((Get-FileHash $speech.FullName).Hash)){
            throw 'Speech archive does not match the catalog embedded in this version'
        }
    }
    $checksums=@("$hash  $($exe.Name)","$zipHash  $($source.Name)")
    if($speech){$checksums+="$((Get-FileHash $speech.FullName -Algorithm SHA256).Hash)  $($speech.Name)"}
    $checksums|Set-Content (Join-Path $dir "ServiceCenter-$version-SHA256.txt") -Encoding utf8NoBOM
    @(
        "## SINAI — Центр служения · $version"
        ''
        if($Preview){
            '**Тестовый выпуск.** Для установки из программы откройте «Настройки → Обновления», выберите «Стабильные и тестовые» и нажмите «Проверить обновления».'
            ''
        }
        $ru
        ''
        "[Диагностика](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/diagnostics.md)"
        "[Команды Telegram](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/phone-phrases.md)"
        "[Память Джарвиса](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/jarvis-memory.md)"
        "[Подсказки стихов](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/sermon-hints.md)"
        "[Материалы, уведомления и права Джарвиса](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/phone-materials.md)"
        "[Управление с телефона](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/54-update-0326.md)"
        "[Хор, шрифты и видео](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/53-update-0325.md)"
        "[Обзор слайдов и анимации](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/52-update-0324.md)"
        "[Поручения в Telegram](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/51-update-0323.md)"
        "[Подключение двух ПК](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/45-update-0314.md)"
        if($speech){
            ''
            "Установите распознавание в разделе «Компоненты» или распакуйте **$($speech.Name)** вручную. [Инструкция](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/46-update-0315.md)"
        }
        ''
        "Для установки на Windows 10/11 x64 скачайте **$($exe.Name)**. Закройте программу перед запуском установщика. Настройки → Обновления."
        ''
        "## SINAI — Центр служіння · $version"
        ''
        if($Preview){
            '**Тестовий випуск.** Для встановлення з програми відкрийте «Налаштування → Оновлення», виберіть «Стабільні й тестові» та натисніть «Перевірити оновлення».'
            ''
        }
        $uk
        ''
        "[Діагностика](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/diagnostics.md)"
        "[Команди Telegram](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/phone-phrases.md)"
        "[Пам'ять Джарвіса](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/jarvis-memory.md)"
        "[Підказки віршів](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/sermon-hints.md)"
        "[Матеріали, сповіщення й права Джарвіса](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/phone-materials.md)"
        "[Керування з телефона](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/54-update-0326.md)"
        "[Хор, шрифти й відео](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/53-update-0325.md)"
        "[Огляд слайдів та анімації](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/52-update-0324.md)"
        "[Доручення в Telegram](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/51-update-0323.md)"
        "[Підключення двох ПК](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/45-update-0314.md)"
        if($speech){
            ''
            "Установіть розпізнавання в розділі «Компоненти» або розпакуйте **$($speech.Name)** вручну. [Інструкція](https://github.com/Kirill1423/ServiceCenter/blob/v$version/docs/46-update-0315.md)"
        }
        ''
        "Для встановлення на Windows 10/11 x64 завантажте **$($exe.Name)**. Закрийте програму перед запуском інсталятора. Налаштування → Оновлення."
        ''
        "GPL-3.0-only · Source code · **$($source.Name)**"
        ''
        "<!-- ServiceCenter-v1 $packet -->"
    )|Set-Content (Join-Path $dir "$version-notes.md") -Encoding utf8NoBOM
    "Signed release manifest for $version"
}finally{$rsa.Dispose();$key.Dispose()}
