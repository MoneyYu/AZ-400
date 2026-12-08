# Legacy AZ-400 Demo Assets

> English is the primary version. [Traditional Chinese (Traditional Chinese)](README.zh-TW.md)

This directory preserves the historical AZ-400 demo, infrastructure, and Pulumi assets without
deleting their Git history. The repository's active demo application and backup infrastructure now
live under `DEMO\APP\` and `TERRAFORM\`.

## Archived folders

| Folder | Original location | Notes |
| --- | --- | --- |
| `TERRAFORM\` | root `TERRAFORM\` | Historical AzureRM 3.x stack and inactive `TEMP\` examples |
| `DEMO\` | root `DEMO\` | Historical module-numbered demos and the original `SimpleWeb.Github.txt` reference |
| `AKSDEMO\` | root `AKSDEMO\` | Historical AKS CLI demo |
| `PULUMI\` | root `PULUMI\` | Independent .NET Core 3.1 Pulumi sample |

Treat these files as reference material. Do not use them for the current AZ-400 delivery without
first reviewing provider versions, credentials, hard-coded endpoints, name collisions, and Azure
policy compatibility. The historical module numbers do not match the current eight-learning-path
course structure.
