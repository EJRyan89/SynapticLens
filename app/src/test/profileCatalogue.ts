import type { components } from '../api/schema'

type Catalogue = components['schemas']['ProfileCatalogueResponse']

/**
 * The conformance catalogue as `GET /api/hl7/profiles` serves it, for tests that render `StandardPicker`.
 *
 * Shared rather than repeated in each suite that mocks the API: three of them render the picker, and three
 * copies of a ten-profile list is the shape the duplication gate exists to catch. Typed from the generated
 * contract, so a served field that changes name breaks this at `tsc` rather than at runtime.
 *
 * It mirrors the real catalogue rather than inventing a small one. The picker's behaviour is *about* this data —
 * which profiles imply which layer, which are pinned to v2.6, which host the waveform module — so a two-profile
 * fixture would exercise the code while asserting nothing an operator would recognise. `ProfileCatalogueEndpointTests`
 * pins the same facts on the server, which is what keeps the two honest about each other.
 */
export const PROFILE_CATALOGUE: Catalogue = {
  profiles: [
    {
      id: 'iti-common',
      domain: 'IheIti',
      requires: [],
      transactions: [],
      messageTypes: [],
      definedOverVersion: null,
      tfRevision: null,
    },
    {
      id: 'pcd-common',
      domain: 'IhePcd',
      requires: [],
      transactions: [],
      messageTypes: [],
      definedOverVersion: null,
      tfRevision: 'DEV TF-2 Rev 10.0',
    },
    {
      id: 'pcd-dec',
      domain: 'IhePcd',
      requires: ['pcd-common'],
      transactions: ['PCD-01'],
      messageTypes: ['ORU^R01^ORU_R01'],
      definedOverVersion: 'V26',
      tfRevision: 'DEV TF-2 Rev 10.0',
    },
    {
      id: 'pcd-acm',
      domain: 'IhePcd',
      requires: ['pcd-common'],
      transactions: ['PCD-04', 'PCD-05'],
      messageTypes: ['ORU^R40^ORU_R40', 'ORA^R41^ORA_R41'],
      definedOverVersion: 'V26',
      tfRevision: 'DEV TF-2 Rev 10.0',
    },
    {
      id: 'pcd-ipec',
      domain: 'IhePcd',
      requires: ['pcd-common'],
      transactions: ['PCD-10'],
      messageTypes: ['ORU^R42^ORU_R01'],
      definedOverVersion: 'V26',
      tfRevision: 'PCD Revision 10.0 2025',
    },
    {
      id: 'pcd-idco',
      domain: 'IhePcd',
      requires: ['pcd-common'],
      transactions: ['PCD-09'],
      messageTypes: ['ORU^R01^ORU_R01'],
      definedOverVersion: 'V26',
      tfRevision: 'PCD Revision 10.0 2025',
    },
    {
      id: 'pcd-piv',
      domain: 'IhePcd',
      requires: ['pcd-common'],
      transactions: ['PCD-03'],
      messageTypes: ['RGV^O15^RGV_O15', 'RRG^O16^RRG_O16'],
      definedOverVersion: 'V26',
      tfRevision: 'PCD Revision 10.0 2025',
    },
    {
      id: 'pcd-memdmc',
      domain: 'IhePcd',
      requires: ['pcd-common'],
      transactions: ['PCD-15'],
      messageTypes: ['ORU^R44^ORU_R44'],
      definedOverVersion: 'V26',
      tfRevision: 'PCD Revision 10.0 2025',
    },
    {
      id: 'pcd-memls',
      domain: 'IhePcd',
      requires: ['pcd-common'],
      transactions: ['PCD-16'],
      messageTypes: ['ORU^R45^ORU_R45'],
      definedOverVersion: 'V26',
      tfRevision: 'PCD Revision 10.0 2025',
    },
    {
      id: 'pcd-pcim',
      domain: 'IhePcd',
      requires: ['pcd-common'],
      transactions: ['DEV-19', 'DEV-51', 'DEV-52'],
      messageTypes: ['QSB^Z66^QSB_Q16', 'QSX^J66^QSX_J01', 'ORU^R01^ORU_R01'],
      definedOverVersion: 'V26',
      tfRevision: 'PCD Revision 10.0 2025',
    },
  ],
  contentModules: [
    {
      id: 'wcm',
      appliesWithin: ['pcd-dec', 'pcd-acm'],
      tfRevision: 'WCM Rev 1.3 (Trial Implementation)',
    },
  ],
}
