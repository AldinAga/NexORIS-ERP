# NexORIS ERP

NexORIS ERP is a native Windows business system for companies that make, distribute and sell goods. It is built as one product that every company adapts through configuration: name, logo, colors, language, modules and rules, without a separate version of the code.

**State: prototypes.** The code here tests ideas before the production application is written. Every company, person and amount in it is invented, and nothing connects to a real fiscal device, tax service, shop or database.

![Overview screen with invented figures](docs/images/overview.png)

## What is here

| Folder | Content |
|---|---|
| [prototypes/white-label](prototypes/white-label/README.md) | The Windows program (WPF, .NET 10): sales, orders, refunds, stock, travel orders, permissions, sample documents, two brands and two languages |
| [prototypes/daily-reports](prototypes/daily-reports/README.md) | Daily reports as PDF, sent on a schedule to a local test mailbox |
| [prototypes/mock-pfr](prototypes/mock-pfr/README.md) | Stand-in for a Serbian fiscal processor, with power cuts and lost answers |
| [prototypes/mock-sef](prototypes/mock-sef/README.md) | Stand-in for the Serbian e-invoice and e-dispatch services |
| [prototypes/mock-shop](prototypes/mock-shop/README.md) | Stand-in for a WooCommerce shop |
| [prototypes/resilience](prototypes/resilience/README.md) | A shop that works without the centre, audit trail, and loss after a failure |
| [config](config) | Defaults, schemas and one invented company, KUĆICA with its program name Oglednik |

## Run the checks

Needs the .NET 10 SDK and Python 3.13.

```bash
dotnet test prototypes/white-label/NexORIS.Prototype.Tests
dotnet test prototypes/daily-reports/NexORIS.Reports.Tests
pip install jsonschema==4.25.1
python tools/config/validate_config.py
python -m unittest discover -s tools/config/tests
python -m unittest discover -s prototypes/mock-pfr
python -m unittest discover -s prototypes/mock-sef
python -m unittest discover -s prototypes/mock-shop
python -m unittest discover -s prototypes/resilience
dotnet run --project prototypes/white-label/NexORIS.Desktop.Tests    # user interface, Windows only
```

The same checks run on every push and pull request.

## Use

All rights reserved. The code can be read here, but using, changing or selling it needs written permission from the owner. The Nunito font has its own open licence in `assets/fonts/nunito/OFL.txt`. Security reports: [SECURITY.md](SECURITY.md).
