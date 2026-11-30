# Ambiente de desenvolvimento: tudo pesado fica no D: (nunca no SSD C:).
# Uso: source tools/dev-env.sh
export DOTNET_ROOT="D:\TranscritorDev\dotnet"
export PATH="/d/TranscritorDev/dotnet:$PATH"
export NUGET_PACKAGES="D:\TranscritorDev\nuget\packages"
export NUGET_HTTP_CACHE_PATH="D:\TranscritorDev\nuget\http-cache"
export NUGET_PLUGINS_CACHE_PATH="D:\TranscritorDev\nuget\plugins-cache"
export DOTNET_CLI_HOME="D:\TranscritorDev\dotnet-home"
export TMP="D:\TranscritorDev\tmp"; export TEMP="D:\TranscritorDev\tmp"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export PIP_NO_CACHE_DIR=1
mkdir -p /d/TranscritorDev/tmp /d/TranscritorDev/nuget /d/TranscritorDev/dotnet-home
