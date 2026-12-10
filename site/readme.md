---
title: "PrintingTools"
layout: simple
og_type: website
---

<div class="pt-hero">
  <div class="pt-eyebrow"><i class="bi bi-printer-fill" aria-hidden="true"></i> Cross-Platform .NET Printing</div>
  <h1>PrintingTools</h1>

  <p class="lead"><strong>PrintingTools</strong> creates PDF and XPS documents and prints them on Windows, macOS, and Linux. It needs no UI framework, so it works in console apps, services, and desktop apps.</p>

  <div class="pt-hero-actions">
    <a class="btn btn-primary btn-lg" href="articles/getting-started/overview"><i class="bi bi-rocket-takeoff" aria-hidden="true"></i> Start Getting Started</a>
    <a class="btn btn-outline-secondary btn-lg" href="api"><i class="bi bi-braces" aria-hidden="true"></i> Browse API</a>
    <a class="btn btn-outline-secondary btn-lg" href="https://github.com/lextudio/PrintingTools"><i class="bi bi-github" aria-hidden="true"></i> GitHub Repository</a>
  </div>
</div>

## Start Here

<div class="pt-link-grid">
  <a class="pt-link-card" href="articles/getting-started/overview">
    <span class="pt-link-card-title"><i class="bi bi-signpost-split" aria-hidden="true"></i> Overview</span>
    <p>See what the library does, what it does not do, and how printing works.</p>
  </a>
  <a class="pt-link-card" href="articles/getting-started/installation">
    <span class="pt-link-card-title"><i class="bi bi-download" aria-hidden="true"></i> Installation</span>
    <p>Choose the packages and check what each system needs.</p>
  </a>
  <a class="pt-link-card" href="articles/getting-started/quickstart-headless">
    <span class="pt-link-card-title"><i class="bi bi-file-earmark-pdf" aria-hidden="true"></i> Headless Quickstart</span>
    <p>Create a report, save it as PDF, and print it from a console app or a service.</p>
  </a>
</div>

## Documentation Sections

<div class="pt-link-grid pt-link-grid--wide">
  <a class="pt-link-card" href="articles/concepts">
    <span class="pt-link-card-title"><i class="bi bi-diagram-3" aria-hidden="true"></i> Concepts</span>
    <p>Architecture, print sessions, pagination, rendering, and diagnostics.</p>
  </a>
  <a class="pt-link-card" href="articles/guides">
    <span class="pt-link-card-title"><i class="bi bi-journal-code" aria-hidden="true"></i> Guides</span>
    <p>The console sample, printing from WPF, migration from the original project, and troubleshooting.</p>
  </a>
  <a class="pt-link-card" href="articles/platforms">
    <span class="pt-link-card-title"><i class="bi bi-pc-display-horizontal" aria-hidden="true"></i> Platforms</span>
    <p>What works on Windows, macOS, and Linux, and what does not.</p>
  </a>
  <a class="pt-link-card" href="articles/advanced">
    <span class="pt-link-card-title"><i class="bi bi-speedometer2" aria-hidden="true"></i> Advanced</span>
    <p>Extension points, CI, and packaging.</p>
  </a>
  <a class="pt-link-card" href="articles/reference">
    <span class="pt-link-card-title"><i class="bi bi-collection" aria-hidden="true"></i> Reference</span>
    <p>Packages, namespaces, the docs pipeline, and the license.</p>
  </a>
  <a class="pt-link-card" href="api">
    <span class="pt-link-card-title"><i class="bi bi-braces-asterisk" aria-hidden="true"></i> API Documentation</span>
    <p>Generated pages for every public type of the four packages.</p>
  </a>
</div>

## Packages

| Package | Purpose |
| --- | --- |
| `LeXtudio.PrintingTools.Core` | Print sessions, tickets, pagination, and diagnostics. |
| `LeXtudio.PrintingTools.Documents` | Text, tables, and images as PDF and XPS. |
| `LeXtudio.PrintingTools.Cups` | Printing on Linux and macOS. |
| `LeXtudio.PrintingTools.Windows` | Printing on Windows. |

The packages are not on nuget.org yet. [Installation](articles/getting-started/installation.md) explains how to get them.

## Repository

- Source code and issues: [github.com/lextudio/PrintingTools](https://github.com/lextudio/PrintingTools)
- Original project, for Avalonia: [github.com/wieslawsoltes/PrintingTools](https://github.com/wieslawsoltes/PrintingTools)
