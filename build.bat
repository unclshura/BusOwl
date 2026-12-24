@echo off
setlocal EnableExtensions

cd /d "%~dp0"
if errorlevel 1 exit /b 1

set "IMAGE=%BINARY_REGISTRY%/busowl:latest"

echo Building %IMAGE%...
docker build --tag "%IMAGE%" .
if errorlevel 1 (
    echo Docker build failed.
    exit /b 1
)

echo Pushing %IMAGE%...
docker push "%IMAGE%"
if errorlevel 1 (
    echo Docker push failed. Authenticate with Docker using: docker login %BINARY_REGISTRY%
    exit /b 1
)

echo Built and pushed %IMAGE%.
