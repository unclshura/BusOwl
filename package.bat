@echo off
setlocal EnableExtensions

set "VERSION_FILE=version.txt"
if not exist "%VERSION_FILE%" (
    echo Missing %VERSION_FILE%.
    exit /b 1
)

for /f "usebackq tokens=1,2,3 delims=." %%a in ("%VERSION_FILE%") do (
    set "MAJOR=%%a"
    set "MINOR=%%b"
    set "PATCH=%%c"
)

if not defined MAJOR (
    echo Invalid version in %VERSION_FILE%.
    exit /b 1
)

set /a PATCH+=1
set "NEW_VERSION=%MAJOR%.%MINOR%.%PATCH%"

if not exist "dist\charts" mkdir "dist\charts"
helm package deploy\helm --version %NEW_VERSION% --app-version %NEW_VERSION% --destination dist\charts
if errorlevel 1 exit /b %errorlevel%
>"%VERSION_FILE%" echo %NEW_VERSION%

if defined BINARY_REGISTRY (
    helm push "dist\charts\busowl-%NEW_VERSION%.tgz" oci://"%BINARY_REGISTRY%"
    if errorlevel 1 exit /b %errorlevel%
)

echo Packaged BusOwl %NEW_VERSION%.
if defined BINARY_REGISTRY echo Pushed chart to oci://%BINARY_REGISTRY%.
