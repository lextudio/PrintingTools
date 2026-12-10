---
title: "Lunet Docs Pipeline"
---

# Lunet Docs Pipeline

PrintingTools uses Lunet for the documentation site and generated API reference.

## Site structure

- `site/config.scriban`: site metadata, bundle setup, and `api.dotnet` configuration
- `site/menu.yml`: top-level navigation
- `site/articles/**`: narrative documentation
- `site/articles/**/menu.yml`: section sidebars
- `site/images/**`: project branding assets
- `site/.lunet/css/template-main.css`: precompiled template stylesheet
- `site/.lunet/css/site-overrides.css`: PrintingTools-specific styling

## Local commands

```bash
./build-docs.sh
./check-docs.sh
./serve-docs.sh
```

The build writes a warning such as `Unable to find xref` for each link to a type that does not exist. Fix these before committing.

PowerShell equivalents are available as `build-docs.ps1`, `check-docs.ps1`, and `serve-docs.ps1`.

## API generation

The generated API reference is built from:

- `src/PrintingTools.Core/PrintingTools.Core.csproj`
- `src/PrintingTools.Cups/PrintingTools.Cups.csproj`
- `src/PrintingTools.Documents/PrintingTools.Documents.csproj`
- `src/PrintingTools.Windows/PrintingTools.Windows.csproj`

The list is in `site/config.scriban`.

## CI and deployment

- `ci.yml` validates that the site builds successfully.
- `docs.yml` publishes `site/.lunet/build/www` to GitHub Pages. It runs only when started manually.

## Output path

All generated site files are written to `site/.lunet/build/www`.
