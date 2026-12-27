<#
.SYNOPSIS
Rebuilds LoadingScreen.dex after changing the Java files. Needs ANDROID_HOME (with a platform and build-tools) and JAVA_HOME.
#>
$ErrorActionPreference = 'Stop'

function Get-Newest($path) {
    $found = Get-ChildItem $path -Directory | Where-Object Name -Match '^(android-)?[\d.]+$' |
        Sort-Object { [version](($_.Name -replace 'android-') + '.0') } | Select-Object -Last 1
    if (-not $found) { throw "Nothing installed in $path" }
    $found.FullName
}

$androidJar = Join-Path (Get-Newest "$env:ANDROID_HOME/platforms") 'android.jar'
$d8 = Join-Path (Get-Newest "$env:ANDROID_HOME/build-tools") 'lib/d8.jar'
$temp = Join-Path ([IO.Path]::GetTempPath()) "LoadingScreen-$PID"
New-Item -ItemType Directory $temp | Out-Null
try {
    & "$env:JAVA_HOME/bin/javac" -nowarn --release 11 -classpath $androidJar -d $temp (Get-ChildItem $PSScriptRoot -Recurse -Filter *.java).FullName
    if ($LASTEXITCODE -ne 0) { throw 'javac failed' }
    & "$env:JAVA_HOME/bin/java" -cp $d8 com.android.tools.r8.D8 --release --min-api 21 --lib $androidJar --output $temp (Get-ChildItem $temp -Recurse -Filter *.class).FullName
    if ($LASTEXITCODE -ne 0) { throw 'd8 failed' }
    Move-Item "$temp/classes.dex" "$PSScriptRoot/LoadingScreen.dex" -Force
} finally {
    Remove-Item $temp -Recurse -Force
}
