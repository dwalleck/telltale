# Do the proposed security controls form a coherent threat model?

Type: grilling
Blocked by: 01, 02, 03, 04, 05, 06, 07, 08, 09, 10, 11, 12, 15, 41, 46, 47, 49

## Question

Draw the trust boundaries for installation, enrollment, collection, derivation, owner queries, reporting, sharing, disposal and recovery on one managed Windows laptop. Include the proxy, scheduled execution, temporary storage, backups and future ingestion boundary. Distinguish accidental disclosure, untrusted inputs, another local user, an escaped copy, a compromised same-user process and loss of the device. Do not assume application checks protect against every actor.

Trace combined failures: trusted workspace with changed settings, authorization withdrawn during a wait, restore of retired data, interrupted credential rotation, and publication after a partial read. Apply the key-separation follow-up in the secret lifecycle answer. For each risk identify the asset, control, enforcement point, residual exposure, responsible party, synthetic check and any unverified policy assumption. Distinguish prevention from detection and recovery.

Reconcile D169–D179 and D182 with the proposed architecture. Recommend what blocks first live use, what requires explicit risk acceptance, and what requires renewed threat modeling or organizational security and privacy review before broader deployment. No elevation, live probes, private operational details or assumption of organizational approval.
