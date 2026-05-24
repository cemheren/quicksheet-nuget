# quicksheet-nuget

[![QuickSheet Extension](https://img.shields.io/badge/QuickSheet-Extension-blue)](https://github.com/cemheren/QuickSheet)

A [QuickSheet](https://github.com/cemheren/QuickSheet) extension that looks up .NET packages on NuGet — version, downloads, license, and install commands — directly in your desktop wallpaper spreadsheet.

## Install

In any QuickSheet cell:

```
ext: github:cemheren/quicksheet-nuget
```

## Usage

```
nuget: Newtonsoft.Json                → version, downloads, install command
nuget: Microsoft.Extensions.Logging   → details for a package
nuget: search json serializer         → top 8 results for "json serializer"
nuget: search dependency injection    → search NuGet gallery
```

## Output example

```
📦 Newtonsoft.Json
Version:    13.0.3
Versions:   48 total
Downloads:  3.2B
Authors:    James Newton-King
License:    MIT

High-performance JSON framework for .NET

Install:
  dotnet add package Newtonsoft.Json --version 13.0.3

PackageReference:
  <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
```

## Requirements

- .NET 9 SDK
- Internet access (NuGet public API — no API key required)
- [QuickSheet](https://github.com/cemheren/QuickSheet) v0.36.0+

## License

MIT
