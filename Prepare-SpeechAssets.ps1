# SPDX-License-Identifier: GPL-3.0-only
param([switch]$SkipSample)
$ErrorActionPreference='Stop'
$model=Join-Path $PSScriptRoot 'tools/speech-models/ggml-tiny.bin'
New-Item -ItemType Directory -Force (Split-Path $model)|Out-Null
$hash='BE07E048E1E599AD46341C8D2A135645097A538221678B7ACDD1B1919C6E1B21'
if(!(Test-Path $model) -or (Get-FileHash $model).Hash -ne $hash){
    $pending=$model+'.download'
    Invoke-WebRequest 'https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-tiny.bin' -OutFile $pending -TimeoutSec 900
    if((Get-FileHash $pending).Hash -ne $hash){throw 'Whisper model checksum mismatch'}
    Move-Item -LiteralPath $pending -Destination $model -Force
}
if(!$SkipSample){
    $sample=Join-Path $PSScriptRoot 'artifacts/speech-test-jfk.wav';New-Item -ItemType Directory -Force (Split-Path $sample)|Out-Null
    if(!(Test-Path $sample) -or (Get-FileHash $sample).Hash -ne '59DFB9A4ACB36FE2A2AFFC14BACBEE2920FF435CB13CC314A08C13F66BA7860E'){Invoke-WebRequest 'https://raw.githubusercontent.com/ggml-org/whisper.cpp/v1.8.3/samples/jfk.wav' -OutFile $sample}
    if((Get-FileHash $sample).Hash -ne '59DFB9A4ACB36FE2A2AFFC14BACBEE2920FF435CB13CC314A08C13F66BA7860E'){throw 'Official inference sample checksum mismatch'}
}
'PASS pinned multilingual Whisper model is ready'
