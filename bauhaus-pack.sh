#!/bin/bash

# Base version number
BASE_VERSION="1.0.0"

# Generate a chronological timestamp (YearMonthDayHourMinuteSecond)
TIMESTAMP=$(date +"%Y%m%d%H%M%S")

# Get the latest short git commit hash
COMMIT_HASH=$(git rev-parse --short HEAD)

# Combine into a strictly chronological NuGet pre-release format
FULL_VERSION="${BASE_VERSION}-bauhaus.${TIMESTAMP}.${COMMIT_HASH}"

echo "Targeting package version: $FULL_VERSION"

rm -rf publish/*

# MinVer runs during `dotnet pack` and overwrites Version and PackageVersion.
# Its supported override input is MinVerVersionOverride; MinVerVersion is output-only.
pack_project() {
  dotnet pack "$1" \
    -c Release \
    -o publish \
    -p:MinVerVersionOverride="$FULL_VERSION" \
    "${@:2}"
}

pack_project src/BlazorBlueprint.Icons.Feather/BlazorBlueprint.Icons.Feather.csproj
pack_project src/BlazorBlueprint.Icons.FontAwesome/BlazorBlueprint.Icons.FontAwesome.csproj
pack_project src/BlazorBlueprint.Icons.Heroicons/BlazorBlueprint.Icons.Heroicons.csproj
pack_project src/BlazorBlueprint.Icons.Lucide/BlazorBlueprint.Icons.Lucide.csproj
pack_project src/BlazorBlueprint.Primitives/BlazorBlueprint.Primitives.csproj

# Components uses stable PackageReferences while packing, rather than local project references.
pack_project src/BlazorBlueprint.Components/BlazorBlueprint.Components.csproj \
  -p:UsePackageReferences=true