# 10. Read documents with open-source libraries, with Document Intelligence as an option

**Status:** accepted, December 2026

## Context

The documents are PDF, Word and Markdown files with headings and tables. Splitting them well needs that structure, not only their text.

## Decision

Put extraction behind a port with two adapters:

- **Local, the default:** PdfPig with Tabula for PDF, the Open XML SDK for Word and Markdig for Markdown.
- **Azure Document Intelligence:** chosen in configuration. Its tests use a response written from Microsoft's documented format, because no Azure resource was created.

We did not use `Microsoft.Extensions.DataIngestion`, which is still in preview.

## Consequences

Local extraction costs nothing. It reads PDFs with one column of text, and takes larger text as headings, so scanned pages and complex layouts need Document Intelligence. Extraction in Azure has not been tested against the live service.
