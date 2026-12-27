@{
    RootModule        = 'TerCmd.Doc.psm1'
    ModuleVersion     = '0.1.0'
    GUID              = '4c6d8e0f-3a5b-4c7d-8e9f-1a2b3c4d5e60'
    Author            = 'TerCmd'
    Description       = 'TerCmd 内置文档与 PDF 批处理（Pandoc / pdfcpu / qpdf / Poppler）'
    PowerShellVersion = '7.0'
    FunctionsToExport = @(
        'doc-convert'
        'pdf-info'
        'pdf-merge'
        'pdf-split'
        'pdf-encrypt'
        'pdf-compress'
        'pdf-to-image'
        'pdf-to-text'
    )
}
