#!/bin/sh
# Uso: ./build.sh [Debug|Release]
cd "$(dirname "$0")" && dotnet build src/PcPokemon.App -c "${1:-Debug}" "-p:AndroidSdkDirectory=$USERPROFILE\\android-sdk" "-p:JavaSdkDirectory=$USERPROFILE\\android-jdk"
