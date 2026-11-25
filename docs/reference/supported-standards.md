# Supported standards

<!-- GENERATED FILE — do not edit by hand.
     Produced from the profile and content-module catalogues by SynapticLens.Hl7.Core.Tests.
     Run `dotnet test tests/SynapticLens.Hl7.Core.Tests` to regenerate. -->

What this build validates and generates against, read from the code rather than written beside it:
the HL7 editions it embeds, the IHE profiles it implements, and the content modules those profiles
admit. **Every profile listed is validated** when selected as a conformance target; the **Generates**
column says which of its message types the Generator can also synthesise, and a profile it cannot
synthesise for is validate-only. The transports and their framing are specified in
[spec-conformance.md](spec-conformance.md), §5.

## HL7 v2 editions

| Edition | MSH-12 | Generatable with no profile applied |
|---|---|---|
| HL7 v2.5.1 | `2.5.1` | `ADT^A01`, `ADT^A02`, `ADT^A03`, `ADT^A04`, `ADT^A08`, `ADT^A11`, `ADT^A13`, `ADT^A24`, `ADT^A28`, `ADT^A31`, `ADT^A37`, `ADT^A40`, `ADT^A47`, `MDM^T02`, `ORM^O01`, `ORU^R01`, `ORU^R40`, `ORU^R42`, `QBP^Q22`, `QBP^Q23`, `RGV^O15` |
| HL7 v2.6 | `2.6` | `ADT^A01`, `ADT^A02`, `ADT^A03`, `ADT^A04`, `ADT^A08`, `ADT^A11`, `ADT^A13`, `ADT^A24`, `ADT^A28`, `ADT^A31`, `ADT^A37`, `ADT^A40`, `ADT^A47`, `MDM^T02`, `ORM^O01`, `ORU^R01`, `ORU^R40`, `ORU^R42`, `QBP^Q22`, `QBP^Q23`, `RGV^O15` |

## IHE profiles

| Profile | Id | Domain | Builds on | Transactions | Message types | HL7 version | Sourced from | Generates |
|---|---|---|---|---|---|---|---|---|
| IHE ITI common constraints | `iti-common` | IHE IT Infrastructure (ITI) | — | — (a common layer over whatever message it is applied to) | — | any | — | — |
| IHE ITI PDQ — Patient Demographics Query [ITI-21] | `iti-pdq` | IHE IT Infrastructure (ITI) | `iti-common` | `ITI-21` | `QBP^Q22^QBP_Q21`, `RSP^K22^RSP_K21`, `ACK^J01^ACK` | v2.5.1 | IHE profile 2.4 (DRAFT) | `QBP^Q22` |
| IHE ITI PIX — Patient Identifier Cross-referencing [ITI-8, ITI-9, ITI-10] | `iti-pix` | IHE IT Infrastructure (ITI) | `iti-common` | `ITI-8`, `ITI-9`, `ITI-10` | `ADT^A01^ADT_A01`, `ADT^A01`, `ADT^A04^ADT_A01`, `ADT^A04`, `ADT^A05^ADT_A01`, `ADT^A05`, `ADT^A08^ADT_A01`, `ADT^A08`, `ADT^A40^ADT_A39`, `ADT^A40`, `ADT^A31^ADT_A05`, `QBP^Q23^QBP_Q21`, `RSP^K23^RSP_K23`, `ACK^A01^ACK`, `ACK^A01`, `ACK^A04^ACK`, `ACK^A04`, `ACK^A05^ACK`, `ACK^A05`, `ACK^A08^ACK`, `ACK^A08`, `ACK^A40^ACK`, `ACK^A40`, `ACK^A31^ACK`, `ACK^A31` | v2.5.1 | IHE profile 2.3 (DRAFT) | `ADT^A01`, `ADT^A04`, `ADT^A08`, `ADT^A31`, `ADT^A40`, `QBP^Q23` |
| IHE ITI PAM — Patient Identity Management [ITI-30] | `iti-pam-identity` | IHE IT Infrastructure (ITI) | `iti-common` | `ITI-30` | `ADT^A28^ADT_A05`, `ADT^A31^ADT_A05`, `ADT^A47^ADT_A30`, `ADT^A40^ADT_A39`, `ADT^A24^ADT_A24`, `ADT^A37^ADT_A37`, `ACK^A28^ACK`, `ACK^A31^ACK`, `ACK^A47^ACK`, `ACK^A40^ACK`, `ACK^A24^ACK`, `ACK^A37^ACK` | v2.5.1 | IHE profile 2.3.1 (DRAFT) | `ADT^A24`, `ADT^A28`, `ADT^A31`, `ADT^A37`, `ADT^A40`, `ADT^A47` |
| IHE ITI PAM — Patient Encounter Management [ITI-31] | `iti-pam-encounter` | IHE IT Infrastructure (ITI) | `iti-common` | `ITI-31` | `ADT^A01^ADT_A01`, `ADT^A02^ADT_A02`, `ADT^A03^ADT_A03`, `ADT^A04^ADT_A01`, `ADT^A05^ADT_A05`, `ADT^A06^ADT_A06`, `ADT^A07^ADT_A06`, `ADT^A08^ADT_A01`, `ADT^A09^ADT_A09`, `ADT^A10^ADT_A09`, `ADT^A11^ADT_A09`, `ADT^A12^ADT_A12`, `ADT^A13^ADT_A01`, `ADT^A14^ADT_A05`, `ADT^A15^ADT_A15`, `ADT^A16^ADT_A16`, `ADT^A21^ADT_A21`, `ADT^A22^ADT_A21`, `ADT^A25^ADT_A21`, `ADT^A26^ADT_A21`, `ADT^A27^ADT_A21`, `ADT^A32^ADT_A21`, `ADT^A33^ADT_A21`, `ADT^A38^ADT_A38`, `ADT^A40^ADT_A39`, `ADT^A44^ADT_A43`, `ADT^A52^ADT_A52`, `ADT^A53^ADT_A52`, `ADT^A54^ADT_A54`, `ADT^A55^ADT_A52`, `ADT^Z99^ADT_A01`, `ACK^A01^ACK`, `ACK^A02^ACK`, `ACK^A03^ACK`, `ACK^A04^ACK`, `ACK^A05^ACK`, `ACK^A06^ACK`, `ACK^A07^ACK`, `ACK^A08^ACK`, `ACK^A09^ACK`, `ACK^A10^ACK`, `ACK^A11^ACK`, `ACK^A12^ACK`, `ACK^A13^ACK`, `ACK^A14^ACK`, `ACK^A15^ACK`, `ACK^A16^ACK`, `ACK^A21^ACK`, `ACK^A22^ACK`, `ACK^A25^ACK`, `ACK^A26^ACK`, `ACK^A27^ACK`, `ACK^A32^ACK`, `ACK^A33^ACK`, `ACK^A38^ACK`, `ACK^A40^ACK`, `ACK^A44^ACK`, `ACK^A52^ACK`, `ACK^A53^ACK`, `ACK^A54^ACK`, `ACK^A55^ACK`, `ACK^Z99^ACK` | v2.5.1 | IHE profile 8.0 (DRAFT) | `ADT^A01`, `ADT^A02`, `ADT^A03`, `ADT^A04`, `ADT^A08`, `ADT^A11`, `ADT^A13`, `ADT^A40` |
| IHE PCD common constraints | `pcd-common` | IHE Devices (DEV), Patient Care Devices | — | — (a common layer over whatever message it is applied to) | — | any | DEV TF-2 Rev 10.0 | — |
| IHE PCD DEC — Communicate PCD Data [PCD-01] | `pcd-dec` | IHE Devices (DEV), Patient Care Devices | `pcd-common` | `PCD-01` | `ORU^R01^ORU_R01` | v2.6 | DEV TF-2 Rev 10.0 | `ORU^R01` |
| IHE PCD ACM — Alert Communication [PCD-04, PCD-05] | `pcd-acm` | IHE Devices (DEV), Patient Care Devices | `pcd-common` | `PCD-04`, `PCD-05` | `ORU^R40^ORU_R40`, `ORA^R41^ORA_R41` | v2.6 | DEV TF-2 Rev 10.0 | `ORU^R40` |
| IHE PCD IPEC — Infusion Pump Event Communication [PCD-10] | `pcd-ipec` | IHE Devices (DEV), Patient Care Devices | `pcd-common` | `PCD-10` | `ORU^R42^ORU_R01` | v2.6 | PCD Revision 10.0 2025 | `ORU^R42` |
| IHE PCD IDCO — Implantable Device Cardiac Observation [PCD-09] | `pcd-idco` | IHE Devices (DEV), Patient Care Devices | `pcd-common` | `PCD-09` | `ORU^R01^ORU_R01` | v2.6 | PCD Revision 10.0 2025 | `ORU^R01` |
| IHE PCD PIV — Point-of-care Infusion Verification [PCD-03] | `pcd-piv` | IHE Devices (DEV), Patient Care Devices | `pcd-common` | `PCD-03` | `RGV^O15^RGV_O15`, `RRG^O16^RRG_O16` | v2.6 | PCD Revision 10.0 2025 | `RGV^O15` |
| IHE PCD MEMDMC — Device Management Communication [PCD-15] | `pcd-memdmc` | IHE Devices (DEV), Patient Care Devices | `pcd-common` | `PCD-15` | `ORU^R44^ORU_R44` | v2.6 | PCD Revision 10.0 2025 | validate only |
| IHE PCD MEMLS — Location Services [PCD-16] | `pcd-memls` | IHE Devices (DEV), Patient Care Devices | `pcd-common` | `PCD-16` | `ORU^R45^ORU_R45` | v2.6 | PCD Revision 10.0 2025 | validate only |
| IHE PCD PCIM — Patient Care Device Infrastructure Management [DEV-19, DEV-51, DEV-52] | `pcd-pcim` | IHE Devices (DEV), Patient Care Devices | `pcd-common` | `DEV-19`, `DEV-51`, `DEV-52` | `QSB^Z66^QSB_Q16`, `QSX^J66^QSX_J01`, `ORU^R01^ORU_R01` | v2.6 | PCD Revision 10.0 2025 | validate only |

## Content modules

| Module | Id | Applies within | Sourced from |
|---|---|---|---|
| IHE PCD WCM — Waveform Content Module | `wcm` | `pcd-dec`, `pcd-acm` | WCM Rev 1.3 (Trial Implementation) |
