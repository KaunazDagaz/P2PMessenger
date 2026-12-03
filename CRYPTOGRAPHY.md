# P2PMessenger Cryptography

This document presents the cryptographic foundation, system architecture, key management design, threat model, and standards rationale of **P2PMessenger**, developed for the bachelor diploma project *"Secure Decentralized P2P Messenger with End-to-End Encryption"*. It reviews the cryptographic concepts applied in the system, compares candidate algorithms and protocol frameworks to justify every design choice, explains the mathematical principles underlying each selected primitive as implemented in the repository, documents where and how cryptography is integrated across layers, and provides full academic references.

For exact binary wire layouts, protocol versions, and reference test vectors, see [`API.md`](API.md). For the local SQLite schema and per-record storage layout, see [`src/P2PMessenger.Storage/README.md`](src/P2PMessenger.Storage/README.md).

## Contents

1. [Overview of Cryptographic Concepts in P2PMessenger](#1-overview-of-cryptographic-concepts-in-p2pmessenger)
2. [Comparative Analysis of Cryptographic Algorithms and Frameworks](#2-comparative-analysis-of-cryptographic-algorithms-and-frameworks)
3. [Mathematical Principles Underlying the Chosen Primitives](#3-mathematical-principles-underlying-the-chosen-primitives)
4. [Cryptographic System Architecture and Key Management](#4-cryptographic-system-architecture-and-key-management)
5. [Justification of Cryptographic Choices](#5-justification-of-cryptographic-choices)
6. [Implementation Quality and Real-World Limitations](#6-implementation-quality-and-real-world-limitations)
7. [Testing, Attack Simulation, and Performance Evaluation](#7-testing-attack-simulation-and-performance-evaluation)
8. [Criterion Compliance and Verification Matrix](#8-criterion-compliance-and-verification-matrix)
9. [References](#9-references)

---

## 1. Overview of Cryptographic Concepts in P2PMessenger

P2PMessenger is a serverless, peer-to-peer messenger for Windows, Linux, and Android that operates directly between peer devices over a shared local Wi-Fi network, a phone's hotspot, or Tor v3 onion services. Because there is no central server, directory, certificate authority, or cloud backup, every security property - confidentiality, integrity, mutual authentication, verifiable group origin attribution, replay resistance, and local data-at-rest protection - must be enforced directly by cryptographic mechanisms on the endpoints.

Six core cryptographic domains work together across the system:

1. **Symmetric Authenticated Encryption with Associated Data (AEAD):** Protects confidentiality and integrity simultaneously while binding protocol metadata (headers, table/column/row coordinates, group epochs) as unencrypted Associated Data (AD). P2PMessenger uses `ChaCha20-Poly1305` [3] for Noise transport frames, `XChaCha20-Poly1305` [4] for group message payloads, per-record SQLite storage, and key wrapping, and hardware-backed `AES-256-GCM` [10], [11] inside the Android Keystore.
2. **Asymmetric Elliptic-Curve Cryptography (Key Agreement and Digital Signatures):** Enables peer key establishment without pre-shared symmetric keys and provides verifiable origin authentication. P2PMessenger uses `X25519` [1] for static and ephemeral Diffie-Hellman key agreement and `Ed25519` [2] for signing contact codes, group records, group messages, relayed group acknowledgements, leave proofs, and removal notices, as well as deriving Tor v3 onion identities [21].
3. **Cryptographic Hash Functions and Keyed Message Authentication Codes (MACs):** Provide collision-resistant transcript digests, human-comparable identity fingerprints, privacy-preserving caller hints, private local-network discovery slots, Tor onion address checksums, and keyed SQLite lookup indices. P2PMessenger uses `BLAKE2b` [5], `SHA3-256` [12], and `SHA-256`/`SHA-512` [13], while strictly excluding broken legacy digests (`MD5`, `SHA-1`).
4. **Key Derivation Functions (HKDF and Memory-Hard Password KDF):** Separates cryptographic keys by domain from high-entropy shared secrets via `HKDF-SHA-256` [6] and Noise's `HMAC-BLAKE2b` construction [7], [16], and stretches user-chosen passphrases against offline brute-force attacks using memory-hard `Argon2id` [8], [20].
5. **Authenticated Key Exchange (AKE) and Traffic Framing:** Establishes mutually authenticated, forward-secret transport sessions in one round trip via the Noise Protocol Framework [16] (`Noise_KK_25519_ChaChaPoly_BLAKE2b` for contacts; `Noise_NKpsk0_25519_ChaChaPoly_BLAKE2b` for one-time QR PC-copy pairing), paired with fixed-class frame padding and persisted seen-message identifiers to prevent replay and reduce length leakage.
6. **Key Management and Platform Key Wrapping:** Enforces strict separation across three independent per-device asymmetric keys, wraps the local database master key using OS key stores (Windows DPAPI, Linux Freedesktop Secret Service, Android Keystore StrongBox/TEE) optionally combined with an `Argon2id`-derived passphrase key, and rotates group keys across ascending epochs upon member departure.

All software primitives come from the audited `libsodium` 1.0.22 native library through `NSec.Cryptography` 26.4.0.

### Summary of Cryptographic Primitives Used in P2PMessenger

| Purpose | Primitive / Construction | Key / Tag / Output Size | Standard | Implementation |
| --- | --- | --- | --- | --- |
| Contact & group signatures | `Ed25519` | 256-bit key, 512-bit signature | RFC 8032 [2], NIST SP 800-186 [15] | [`Ed25519KeyPair.cs`](src/P2PMessenger.Core/Crypto/Ed25519KeyPair.cs) |
| Diffie-Hellman key agreement | `X25519` (Curve25519) | 256-bit key, 256-bit secret | RFC 7748 [1], NIST SP 800-186 [15] | [`X25519Agreement.cs`](src/P2PMessenger.Core/Crypto/X25519Agreement.cs), [`X25519PublicKey.cs`](src/P2PMessenger.Core/Crypto/X25519PublicKey.cs) |
| 1-to-1 peer session AKE | `Noise_KK_25519_ChaChaPoly_BLAKE2b` | 256-bit keys, 512-bit hash | Noise Rev. 34 [16] | [`KkHandshake.cs`](src/P2PMessenger.Core/Noise/KkHandshake.cs), [`SymmetricState.cs`](src/P2PMessenger.Core/Noise/SymmetricState.cs) |
| One-time PC copy AKE | `Noise_NKpsk0_25519_ChaChaPoly_BLAKE2b` | 256-bit keys + 256-bit PSK | Noise Rev. 34 [16] | [`NkPsk0Handshake.cs`](src/P2PMessenger.Core/Noise/NkPsk0Handshake.cs) |
| Transport frame AEAD | `ChaCha20-Poly1305` | 256-bit key, 96-bit nonce, 128-bit tag | RFC 8439 [3] | [`CipherState.cs`](src/P2PMessenger.Core/Noise/CipherState.cs) |
| Storage, group & wrap AEAD | `XChaCha20-Poly1305` | 256-bit key, 192-bit nonce, 128-bit tag | `draft-irtf-cfrg-xchacha-03` [4] | [`RecordKeys.cs`](src/P2PMessenger.Storage/Protection/RecordKeys.cs), [`GroupKey.cs`](src/P2PMessenger.Core/Groups/GroupKey.cs), [`PassphraseKeyWrap.cs`](src/P2PMessenger.Storage/Protection/PassphraseKeyWrap.cs) |
| Android hardware key wrap | `AES-256-GCM` (StrongBox / TEE) | 256-bit key, 96-bit IV, 128-bit tag | FIPS 197 [10], NIST SP 800-38D [11] | [`AndroidKeystoreKeys.cs`](src/P2PMessenger.Android/KeyStores/AndroidKeystoreKeys.cs), [`AndroidKeystoreKeyProtector.cs`](src/P2PMessenger.Android/KeyStores/AndroidKeystoreKeyProtector.cs) |
| Transcript hash, fingerprints, MACs | `BLAKE2b` (512 / 256 / 128-bit) | 64 / 32 / 16-byte output | RFC 7693 [5] | [`Digests.cs`](src/P2PMessenger.Core/Crypto/Digests.cs), [`NoiseHash.cs`](src/P2PMessenger.Core/Noise/NoiseHash.cs), [`Fingerprint.cs`](src/P2PMessenger.Core/Identity/Fingerprint.cs), [`ConnectionHint.cs`](src/P2PMessenger.Core/Sessions/ConnectionHint.cs), [`Announcement.cs`](src/P2PMessenger.Core/Discovery/Announcement.cs) |
| Tor v3 `.onion` checksum | `SHA3-256` | 256-bit digest (2-byte checksum) | FIPS 202 [12], Tor `rend-spec-v3` [21] | [`OnionAddress.cs`](src/P2PMessenger.Core/Identity/OnionAddress.cs) |
| Onion seed expansion | `SHA-512` (clamped) | 512-bit expanded key | FIPS 180-4 [13], RFC 8032 [2], Tor `rend-spec-v3` [21] | [`OnionServiceKey.cs`](src/P2PMessenger.Core/Identity/OnionServiceKey.cs) |
| Subkey derivation | `HKDF-SHA-256` & `HMAC-BLAKE2b` | 256-bit / 512-bit derived keys | RFC 5869 [6], RFC 2104 [7] | [`PairwiseKeys.cs`](src/P2PMessenger.Core/Sessions/PairwiseKeys.cs), [`RecordKeys.cs`](src/P2PMessenger.Storage/Protection/RecordKeys.cs), [`NoiseHash.cs`](src/P2PMessenger.Core/Noise/NoiseHash.cs) |
| Passphrase key derivation | `Argon2id` (64 MiB, 3 passes, 1 lane) | 256-bit key, 128-bit salt | RFC 9106 [8] | [`PassphraseKdf.cs`](src/P2PMessenger.Storage/Protection/PassphraseKdf.cs), [`PassphraseKeyWrap.cs`](src/P2PMessenger.Storage/Protection/PassphraseKeyWrap.cs) |
| Desktop OS key wrapping | Windows DPAPI / Linux Secret Service | 256-bit wrapped data key | OS security APIs, OWASP MASVS [25] | [`DpapiKeyProtector.cs`](src/P2PMessenger.Desktop/KeyStores/DpapiKeyProtector.cs), [`SecretServiceKeyProtector.cs`](src/P2PMessenger.Desktop/KeyStores/SecretServiceKeyProtector.cs) |

---

## 2. Comparative Analysis of Cryptographic Algorithms and Frameworks

Every algorithm in P2PMessenger was selected by comparing standard cryptographic families against the project's operational constraints: cross-platform deployment on x64 desktops and ARMv7/ARM64 Android devices, serverless peer-to-peer operation over constrained hotspots and Tor circuits, QR-code size budgets, and zero reliance on custom cryptographic primitives.

### 2.1. Symmetric Authenticated Encryption

| Algorithm | Key / Nonce / Tag | Random-Nonce Safety | Software Side-Channel Safety | Hardware Support | Role in P2PMessenger |
| --- | --- | --- | --- | --- | --- |
| `ChaCha20-Poly1305` [3] | 256 / 96 / 128 bit | Counter-based only | Constant-time ARX (no S-boxes) | SIMD (AVX2/NEON) | **Selected** for Noise transport frames |
| `XChaCha20-Poly1305` [4] | 256 / 192 / 128 bit | Safe (≈ `2^96` birthday bound) | Constant-time ARX (no S-boxes) | SIMD (AVX2/NEON) | **Selected** for SQLite records, groups, key wraps |
| `AES-256-GCM` [10], [11] | 256 / 96 / 128 bit | Unsafe past ≈ `2^32` random IVs | Needs AES-NI / ARMv8-Crypto | Dedicated HW (AES-NI, StrongBox/TEE) | **Selected** inside Android Keystore only |
| `AES-256-CBC + HMAC-SHA-256` | 256+256 / 128 / 256 bit | Safe if random IV + EtM | Padding-oracle and S-box risks | AES-NI / SHA-NI | **Rejected** (more error-prone, non-AEAD native) |

**Justification:**
- **Why `ChaCha20-Poly1305` for transport:** P2PMessenger targets older 32-bit `armeabi-v7a` Android phones alongside modern ARM64 and x64 systems. Pure software AES implementations that rely on lookup tables are vulnerable to cache-timing attacks, whereas ChaCha20 uses only 32-bit addition, XOR, and constant-distance rotation (ARX), running in constant time on every CPU architecture. Inside Noise sessions, nonces are strict 64-bit monotonic counters managed by [`CipherState`](src/P2PMessenger.Core/Noise/CipherState.cs), making the 96-bit nonce completely safe.
- **Why `XChaCha20-Poly1305` for storage, groups, and wrapping:** Per-record database encryption and multi-device group messaging cannot safely rely on persisted nonce counters: restoring an old database snapshot or concurrent writes would risk catastrophic nonce reuse. Extending the nonce to 192 bits via `HChaCha20` makes purely random nonces collision-free in practice without state synchronization.
- **Why `AES-256-GCM` inside Android Keystore:** Android's hardware-backed StrongBox and TEE modules natively implement `AES/GCM/NoPadding` with non-exportable keys and hardware-generated random IVs (`SetRandomizedEncryptionRequired(true)` in [`AndroidKeystoreKeys.cs`](src/P2PMessenger.Android/KeyStores/AndroidKeystoreKeys.cs)). Because P2PMessenger creates a fresh Keystore key alias for each 32-byte wrapped data key or share, each key encrypts a single value, eliminating GCM's random-IV collision bound.

### 2.2. Asymmetric Cryptography (Key Agreement and Digital Signatures)

| Family / Algorithm | Classical Security | Public Key / Signature Size | Twist & Constant-Time Properties | Nonce-Reuse Risk | Role in P2PMessenger |
| --- | --- | --- | --- | --- | --- |
| `X25519` / `Ed25519` [1], [2], [18], [19] | ≈ 128 bits | 32 B / 64 B | Complete / ladder constant-time; twist-secure | None (deterministic Ed25519) | **Selected** for identity, Noise DH, signatures, Tor v3 |
| `NIST P-256` (`ECDH` / `ECDSA`) [15] | 128 bits | 65 B (33 B comp.) / 64 B | Requires explicit point validation | High (k-reuse leaks private key) | **Rejected** (ECDSA nonce fragility, not native to Tor v3) |
| `RSA-3072` / `RSA-4096` [14] | 128 / ≈ 140 bits | 384-512 B / 384-512 B | Padding-oracle risks (PKCS #1 v1.5) | N/A | **Rejected** (12× larger keys/signatures, slow mobile keygen) |

**Justification:**
- **Compactness for QR codes and constrained links:** A P2PMessenger contact code carries an identity public key, a Noise static public key, a 35-byte Tor v3 onion address, a display name, and an identity signature. With `Ed25519`/`X25519`, the complete binary code is 166-229 bytes (272-373 Base32 characters [9]), fitting comfortably in an alphanumeric QR code of Version 10-12 (57×57 to 65×65 modules) that scans reliably on phone cameras and webcams. Equivalent 128-bit `RSA-3072` keys and signatures would exceed 1,100 bytes before encoding, making mutual QR scanning impractical and inflating every Noise handshake flight well beyond a single 498-byte Tor relay cell.
- **Misuse resistance and Tor alignment:** `Ed25519` derives its signing nonce deterministically from the private key prefix and message (`SHA-512`), eliminating the catastrophic private-key recovery attacks that afflict randomized `ECDSA` under weak RNGs. Curve25519's Montgomery ladder and Edwards complete addition formulas avoid secret-dependent branches and invalid-curve attacks. Furthermore, Tor v3 onion services natively mandate `Ed25519` identity keys [21].
- **Key separation by purpose:** Rather than converting an `Ed25519` key into an `X25519` key or reusing one seed across domains, [`KeySet`](src/P2PMessenger.Core/Identity/KeySet.cs) generates three independent 256-bit keys: an `Ed25519` identity key, an `X25519` static key, and an `Ed25519` onion-service key. The identity key cryptographically binds the other two by signing the contact code and entering the Noise prologue.

### 2.3. Cryptographic Hash Functions and MACs

| Algorithm | Construction | Output Size | Length-Extension Resistant | Native Keyed Mode | Role in P2PMessenger |
| --- | --- | --- | --- | --- | --- |
| `BLAKE2b` [5] | HAIFA / ChaCha-derived ARX | 128 / 256 / 512 bit | Yes | Yes (keyed MAC) | **Selected** for Noise hash, fingerprints, hints, discovery, DB lookups |
| `SHA3-256` [12] | `Keccak-f[1600]` sponge | 256 bit | Yes | Via KMAC (not used) | **Selected** for Tor v3 `.onion` address checksum |
| `SHA-256` / `SHA-512` [13] | Merkle-Damgård | 256 / 512 bit | No (requires HMAC) | No (uses HMAC [7]) | **Selected** for `HKDF-SHA-256`, `ADD_ONION` seed expansion, release checksums |
| `MD5` / `SHA-1` | Merkle-Damgård | 128 / 160 bit | No | No | **Excluded** (broken collision resistance) |

**Justification:**
- `BLAKE2b` delivers high 64-bit software speed, supports native keyed hashing immune to length-extension attacks, and is natively exposed by `libsodium`/`NSec` at 128-, 256-, and 512-bit widths. It powers Noise's 512-bit transcript hash, 256-bit group record hashes and SQLite lookup MACs, 128-bit connection hints, and 64-bit LAN discovery slots.
- `SHA3-256` is mandated by Tor's `rend-spec-v3` [21] for the 2-byte `.onion` checksum. Using `libsodium` 1.0.22's `SHA3-256` through `NSec` lets [`OnionAddress`](src/P2PMessenger.Core/Identity/OnionAddress.cs) compute and validate v3 onion addresses deterministically on Windows, Linux, and Android without starting `tor` or adding another cryptographic library.
- `SHA-256` backs standard RFC 5869 `HKDF-SHA-256` [6] key derivation (supported directly by `NSec`), and `SHA-512` performs the RFC 8032 / Tor `ADD_ONION` seed expansion in [`OnionServiceKey`](src/P2PMessenger.Core/Identity/OnionServiceKey.cs).

### 2.4. Password-Based Key Derivation

| Algorithm | Hardness Class | Side-Channel Defense | GPU / ASIC Resistance | Password Length Limit | Role in P2PMessenger |
| --- | --- | --- | --- | --- | --- |
| `Argon2id` [8], [20] | Memory-hard (hybrid) | Data-independent first half-pass | High (memory bandwidth bound) | None | **Selected** (`m = 64 MiB`, `t = 3`, `p = 1`) |
| `scrypt` | Memory-hard | Data-dependent lookups only | High | None | **Rejected** (lacks Argon2i side-channel protection) |
| `PBKDF2-HMAC-SHA256` | CPU-hard only | Constant-time HMAC | Low (highly parallel on GPUs/ASICs) | None | **Rejected** (weak against offline GPU cracking) |
| `bcrypt` | Blowfish key setup | Fixed 4 KiB state | Moderate (small RAM footprint) | 72 bytes | **Rejected** (truncates long passphrases, tiny memory) |

**Justification:**
`Argon2id` (winner of the Password Hashing Competition and standardized in RFC 9106 [8]) is the modern consensus choice for passphrase-based key derivation. P2PMessenger configures `PassphraseKdf.Default` ([`PassphraseKdf.cs`](src/P2PMessenger.Storage/Protection/PassphraseKdf.cs)) to RFC 9106's second recommended profile - `65,536 KiB` (64 MiB) of memory, `3` passes, and `1` lane (matching `libsodium`'s single-lane API) - with a 16-byte random salt and NFKC Unicode normalization. Larger profiles (256 MiB or 1 GiB) risk out-of-memory pressure or multi-second stalls on older Android 8+ devices, whereas 64 MiB / 3 passes unlocks in under 1 second on mobile hardware while making offline brute-force costly. Moreover, whenever a platform key store is present, `Argon2id` is combined with a hardware/OS-protected 32-byte share (Section 3.5), eliminating offline passphrase guessing against copied database files altogether.

### 2.5. Authenticated Key Exchange and Secure Messaging Frameworks

| Framework / Protocol | Infrastructure Required | Handshake RTT | Mutual Auth Model | Forward Secrecy | Role in P2PMessenger |
| --- | --- | --- | --- | --- | --- |
| `Noise_KK` / `Noise_NKpsk0` [16] | None (serverless) | 1 RTT (2 flights) | Pre-exchanged static keys (`KK`) or QR pubkey + PSK (`NKpsk0`) | Per-session ephemeral DH (`ee`) | **Selected** for contact sessions and PC copy |
| `TLS 1.3` [22] | X.509 PKI / CAs | 1 RTT | Server cert (+ optional client cert) | Per-session ephemeral DH | **Rejected** (PKI/client-server mismatch, large cert overhead) |
| `Signal (X3DH + Double Ratchet)` [24] | Prekey server for X3DH | 0-1 RTT (via server) | Identity key + prekey bundles | Per-message ratcheting + PCS | **Rejected** for Release 1 (requires prekey server; high state complexity) |
| `MLS` [23] | Delivery & Auth Service | Group-epoch commits | TreeKEM + credentials | Continuous group FS/PCS | **Rejected** for Release 1 (targets large dynamic groups with server ordering) |
| `OpenPGP` | Keyservers / WoT | Asynchronous (no session) | Long-term static encryption | None (static key decryption) | **Rejected** (no forward secrecy, metadata exposure) |

**Justification:**
- **Fit of `Noise_KK`:** In P2PMessenger, contacts always exchange signed contact codes before connecting. `Noise_KK_25519_ChaChaPoly_BLAKE2b` is specifically designed for two parties who already know each other's static public keys, completing mutual authentication and forward-secret key agreement in exactly two 48-byte Noise messages (82-byte first flight including the 32-byte hint and 2-byte length header, followed by a 50-byte response).
- **Fit of `Noise_NKpsk0`:** Phone-to-PC read-only chat copying pairs two devices temporarily without adding the PC as a permanent contact. `Noise_NKpsk0_25519_ChaChaPoly_BLAKE2b` authenticates the PC via a fresh ephemeral X25519 public key and authenticates the phone via a fresh 256-bit pre-shared key carried in a one-time QR code, closing the listening port immediately upon authentication.
- **Direct Noise state machine on `NSec`:** No actively maintained .NET Noise library on `libsodium` exists; implementing the small `CipherState`, `SymmetricState`, `KkHandshake`, and `NkPsk0Handshake` state machines directly over `NSec.Cryptography` keeps all private keys inside `NSec.Key` protected-memory objects, relies solely on `libsodium` primitives, and is verified byte-for-byte against published Noise vectors (`tests/P2PMessenger.Core.Tests/Noise/NoiseVectorTests.cs`).
- **Group trade-off:** Rather than implementing MLS TreeKEM or per-member Sender Keys ratchets for small offline-first groups, P2PMessenger combines Noise KK pairwise channels with Encrypt-then-Sign group messages and single-authority epoch key rotation on leave/removal, keeping offline multi-hop pass-on simple and deterministic.

### 2.6. Considered Out-of-Scope Paradigms

- **Homomorphic Encryption (BFV, BGV, CKKS, TFHE):** Homomorphic encryption enables an untrusted remote server to evaluate circuits directly over encrypted user data. Because P2PMessenger has no server - all messages reside strictly on user-controlled devices and indexed lookups use deterministic keyed `BLAKE2b` MACs - homomorphic encryption's severe computational overhead and ciphertext expansion solve a problem that does not exist in this architecture.
- **Post-Quantum Cryptography (NIST FIPS 203 ML-KEM [17], FIPS 204 ML-DSA):** Classical `X25519` and `Ed25519` rely on the Elliptic-Curve Discrete Logarithm Problem, which would be broken by a sufficiently large fault-tolerant quantum computer running Shor's algorithm (creating a harvest-now-decrypt-later risk for recorded network traffic). Conversely, P2PMessenger's 256-bit symmetric primitives (`ChaCha20-Poly1305`, `XChaCha20-Poly1305`, `AES-256-GCM`, `BLAKE2b-256`, `SHA3-256`) retain at least 128 bits of post-quantum security against Grover's algorithm, and `Noise_NKpsk0`'s 256-bit QR pre-shared key already provides symmetric post-quantum confidentiality for local PC copies. Upgrading peer handshakes to hybrid post-quantum Noise (`ML-KEM-768 + X25519`) is a natural future extension once standardized KEM support ships in `libsodium`/`NSec`.

---

## 3. Mathematical Principles Underlying the Chosen Primitives

### 3.1. X25519 Elliptic-Curve Diffie-Hellman

`X25519` [1], [18] performs Diffie-Hellman key agreement over the Montgomery elliptic curve Curve25519 defined over the prime field `F_p` with `p = 2^255 - 19`:

```text
E(F_p): v² = u³ + 486662·u² + u
```

The curve has order `#E(F_p) = 8 · ℓ`, where the large prime subgroup order is:

```text
ℓ = 2^252 + 27742317777372353535851937790883648493
```

with cofactor `h = 8` and base point `u`-coordinate `u(G) = 9`. Given a 32-byte private scalar `k`, RFC 7748 clamping clears the three least-significant bits (`k ≡ 0 (mod 8)`, annihilating the small cofactor subgroup), clears bit 255, and sets bit 254 (fixing the bit length so the constant-time Montgomery ladder executes an identical sequence of field operations for every scalar). Scalar multiplication computes the `u`-coordinate of `[k]P` directly in projective coordinates without recovering `v`:

```text
s = X25519(k_A, X25519(k_B, G)) = X25519(k_B, X25519(k_A, G))
```

Breaking `X25519` requires solving the Computational Diffie-Hellman (CDH) problem in the prime-order subgroup of size `ℓ`, which costs `≈ √(π · ℓ / 4) ≈ 2^125.8` group operations via Pollard's rho algorithm.

**Implementation safeguards:** [`X25519PublicKey.cs`](src/P2PMessenger.Core/Crypto/X25519PublicKey.cs) enforces canonical field encodings (bit 255 clear and little-endian integer strictly below `2^255 - 19`) and rejects small-order public keys by verifying that an agreement does not produce the all-zero point. [`X25519Agreement.cs`](src/P2PMessenger.Core/Crypto/X25519Agreement.cs) delegates scalar multiplication to `libsodium` via `NSec`, rejecting all-zero outputs and zeroing temporary raw shared-secret buffers after key mixing.

### 3.2. Ed25519 Digital Signatures and Domain Separation

`Ed25519` [2], [19] is a deterministic Schnorr-type signature scheme over the twisted Edwards curve birationally equivalent to Curve25519 over `F_p` (`p = 2^255 - 19`):

```text
-x² + y² = 1 - (121665 / 121666)·x²·y²
```

Because `d = -121665 / 121666` is non-square in `F_p`, the Edwards addition law is **complete** (valid for all pairs of points, including doubling and identity, with no exceptional branches).

1. **Key generation and expansion:** A 32-byte uniform random seed `k` is hashed via `SHA-512(k) = (h_0, ..., h_63)`. The lower 32 bytes are clamped (`h[0] &= 248`, `h[31] &= 127`, `h[31] |= 64`) to form the secret scalar `a`; the public key is the compressed encoding of `A = [a]B`, and the upper 32 bytes form the nonce prefix `p_prefix`. [`OnionServiceKey.cs`](src/P2PMessenger.Core/Identity/OnionServiceKey.cs) applies this exact expansion to supply the `ED25519-V3` private key to `tor`'s `ADD_ONION` command.
2. **Deterministic signing:** For message `M`:

```text
r      = SHA-512(p_prefix || M) mod ℓ,      R = [r]B
k_chal = SHA-512(R || A || M)   mod ℓ,      S = (r + k_chal · a) mod ℓ
```

The 64-byte signature is the concatenation `(R || S)`.
3. **Verification:** The verifier checks that `S < ℓ` (canonical scalar, preventing signature malleability) and verifies:

```text
[8S]B = [8]R + [8·k_chal]A
```

**Domain separation:** Because the same `Ed25519` identity key signs multiple object types across P2PMessenger, every signature prepends a unique ASCII context label to the signed bytes, making cross-protocol signature replay mathematically impossible:

| Signed Object | ASCII Domain Prefix | Source File |
| --- | --- | --- |
| Contact code | `P2PM/contact-code/v1` | [`ContactCode.cs`](src/P2PMessenger.Core/Contacts/ContactCode.cs) |
| Group membership record | `P2PM/group-record/v1` | [`GroupRecord.cs`](src/P2PMessenger.Core/Groups/GroupRecord.cs) |
| Group message envelope | `P2PM/group-message/v1` | [`GroupMessage.cs`](src/P2PMessenger.Core/Groups/GroupMessage.cs) |
| Signed group acknowledgement | `P2PM/group-ack/v1` | [`GroupAcknowledgement.cs`](src/P2PMessenger.Core/Groups/GroupAcknowledgement.cs) |
| Signed group leave / handover | `P2PM/group-leave/v1` | [`GroupLeave.cs`](src/P2PMessenger.Core/Groups/GroupLeave.cs) |
| Signed keyless removal notice | `P2PM/group-removed/v1` | [`GroupRemoved.cs`](src/P2PMessenger.Core/Groups/GroupRemoved.cs) |

### 3.3. Authenticated Encryption: ChaCha20-Poly1305, XChaCha20-Poly1305, and AES-256-GCM

#### ChaCha20-Poly1305 (RFC 8439)
ChaCha20 [3] initializes a 4 × 4 matrix of 32-bit words from four ASCII constants (`"expand 32-byte k"`), a 256-bit key, a 32-bit block counter, and a 96-bit nonce. It executes 20 rounds (10 column rounds alternating with 10 diagonal rounds) of the ARX quarter-round on words `(a, b, c, d)`, where `+` denotes addition modulo `2^32` and `<<<` denotes left bit-rotation:

```text
a ← (a + b) mod 2^32;    d ← (d ⊕ a) <<< 16
c ← (c + d) mod 2^32;    b ← (b ⊕ c) <<< 12
a ← (a + b) mod 2^32;    d ← (d ⊕ a) <<< 8
c ← (c + d) mod 2^32;    b ← (b ⊕ c) <<< 7
```

The resulting state is added word-wise modulo `2^32` to the initial matrix to form a 64-byte keystream block, which is XORed with the plaintext.

Poly1305 [3] derives a single-use 256-bit authenticator key `(r, s)` from ChaCha20 block 0 (clamping specific bits of `r`), encodes the padded Associated Data, padded ciphertext, and their 64-bit little-endian lengths into 16-byte blocks `c_1, ..., c_q` (each appended with a `0x01` byte), and computes the 128-bit authentication tag over the prime field `F_(2^130 - 5)`:

```text
T = ( ( Σ_{i=1..q} c_i · r^(q - i + 1) mod (2^130 - 5) ) + s ) mod 2^128
```

Because every keystream and one-time Poly1305 key depends on `(K, N)`, a nonce must never repeat under the same key. [`CipherState.cs`](src/P2PMessenger.Core/Noise/CipherState.cs) encodes a strict 64-bit little-endian counter into the trailing 8 bytes of the 12-byte nonce, refuses encryption/decryption at the reserved nonce `2^64 - 1`, refuses to operate after disposal, and zeroes plaintext buffers on authentication failure.

#### XChaCha20-Poly1305
To safely support stateless random nonces in storage, groups, and key wrapping, `XChaCha20-Poly1305` [4] accepts a 192-bit random nonce `N = N[0..16] || N[16..24]`. It first runs `HChaCha20` (the 20-round ChaCha core without final matrix addition) on `(K, N[0..16])`, extracting the first and last rows as a fresh 256-bit subkey `K'`, and then invokes standard `ChaCha20-Poly1305` with key `K'` and 96-bit nonce `0x00000000 || N[16..24]`. For `q` random encryptions under one key, the birthday collision probability is bounded by:

```text
Pr[nonce collision] ≤ q·(q - 1) / (2 · 2^192) ≈ q² / 2^193
```

Even after `q = 2^64` records, the collision probability remains below `2^-65`. In [`RecordKeys.cs`](src/P2PMessenger.Storage/Protection/RecordKeys.cs), every stored SQLite value binds its table name, column name, and 64-bit row key as AAD (`P2PM/storage/v1 || 0x00 || table || 0x00 || column || 0x00 || rowKey`), preventing ciphertext relocation across rows or columns.

#### AES-256-GCM (Android Keystore)
Inside [`AndroidKeystoreKeys.cs`](src/P2PMessenger.Android/KeyStores/AndroidKeystoreKeys.cs), Android StrongBox/TEE wraps each 32-byte data key or share using 14-round `AES-256` in Counter mode combined with `GHASH` polynomial multiplication in `GF(2^128)` modulo `x^128 + x^7 + x^2 + x + 1` [10], [11], with a hardware-generated 96-bit IV, 128-bit tag, and AAD binding `P2PM/data-key/android-keystore/v1`, format byte `0x01`, and the 16-byte key ID.

### 3.4. Hash Functions, Keyed MACs, Fingerprints, and HKDF

- **BLAKE2b (RFC 7693) [5]:** Iterates a 12-round, 64-bit ARX compression function `G` over 128-byte message blocks with an 8-word chaining state initialized from SHA-512 fractional square roots XORed with a parameter block (digest length, key length, fanout, depth). In keyed MAC mode, the key is zero-padded into the first 128-byte block, yielding a PRF/MAC immune to length-extension attacks.
  - **Identity fingerprints ([`Fingerprint.cs`](src/P2PMessenger.Core/Identity/Fingerprint.cs)):** Computes `h = BLAKE2b-256("P2PM/fingerprint/v1" || A)` and maps six consecutive 5-byte big-endian chunks modulo `100,000` to 30 decimal digits (`6 × 5` groups), giving `log2(10^30) ≈ 99.66` bits of entropy per identity key. Displaying each user's fingerprint separately in key order forces a key-swapping attacker to find a `2^99.66`-work second preimage for a fixed key rather than a `2^50`-work birthday collision on a combined pairwise hash.
  - **Connection hints and discovery slots:** [`ConnectionHint.cs`](src/P2PMessenger.Core/Sessions/ConnectionHint.cs) binds a 16-byte random nonce with `BLAKE2b-128` under the contact's pairwise hint key (`P2PM/connection-hint/v1`); [`Announcement.cs`](src/P2PMessenger.Core/Discovery/Announcement.cs) places 8-byte truncated `BLAKE2b-128` tags (`P2PM/announcement/v1 || side || nonce || port`) into randomized positions among 32 slots (filling unused slots with random bytes), hiding contact lists and preventing cross-announcement linkage.
  - **Constant-time lookup verification:** [`RecordKeys.cs`](src/P2PMessenger.Storage/Protection/RecordKeys.cs) computes 256-bit keyed `BLAKE2b` lookup MACs (`P2PM/lookup/v1/<domain> || 0x00 || value`) and verifies them on load using `CryptographicOperations.FixedTimeEquals`.
- **SHA3-256 (FIPS 202) [12]:** Uses the `Keccak-f[1600]` sponge permutation (24 rounds of `θ, ρ, π, χ, ι` over a 5 × 5 × 64-bit state) with bitrate `r = 1088` bits and capacity `c = 512` bits (providing 256-bit preimage and collision resistance). [`OnionAddress.cs`](src/P2PMessenger.Core/Identity/OnionAddress.cs) computes the Tor v3 checksum as:

```text
checksum = SHA3-256(".onion checksum" || P || 0x03)[0..2]
```

and encodes `P || checksum || 0x03` in lowercase unpadded Base32 [9] followed by `.onion`.
- **HMAC (RFC 2104) [7] and HKDF (RFC 5869) [6]:**

```text
HMAC_H(K, m) = H((K' ⊕ opad) || H((K' ⊕ ipad) || m))

PRK  = HMAC(salt, IKM)
T(i) = HMAC(PRK, T(i - 1) || info || byte(i))
```

P2PMessenger uses `HKDF-SHA-256` with distinct ASCII domain labels in [`PairwiseKeys.cs`](src/P2PMessenger.Core/Sessions/PairwiseKeys.cs) (`P2PM/pairwise/v1` → `P2PM/pairwise-key/v1` and `P2PM/announcement-key/v1`), [`RecordKeys.cs`](src/P2PMessenger.Storage/Protection/RecordKeys.cs) (`P2PM/storage/v1` → `record-key` and `lookup-key`), and [`PassphraseKeyWrap.cs`](src/P2PMessenger.Storage/Protection/PassphraseKeyWrap.cs), while [`NoiseHash.cs`](src/P2PMessenger.Core/Noise/NoiseHash.cs) implements RFC 2104 `HMAC-BLAKE2b` and 2-/3-output Noise `HKDF` for handshake key scheduling.

### 3.5. Argon2id and Hybrid Keystore-Passphrase Wrapping

`Argon2id` [8], [20] allocates a memory matrix of `m = 65,536` blocks of 1 KiB (64 MiB) arranged in `p = 1` lane and iterates `t = 3` passes over four slices per pass. Each new block is computed from the previous block and a reference block via the BLAKE2b-based compression function `G`:
- During the **first half of pass 0** (slices 0 and 1), reference indices are generated independently of the password (`Argon2i` mode), defending against cache-timing side channels.
- During the **second half of pass 0 and passes 1-2**, reference indices depend on the preceding block's data (`Argon2d` mode), maximizing time-memory trade-off penalties against GPU and ASIC cracking hardware.

Passphrases are NFKC-normalized and UTF-8-encoded before derivation ([`PassphraseKeyWrap.cs`](src/P2PMessenger.Storage/Protection/PassphraseKeyWrap.cs)). When a platform key store is available (Format 2), the database master key is wrapped under a hybrid key combining the `Argon2id` output `k_pw` with a 32-byte keystore-protected random share `s_hw`:

```text
PRK    = HKDF-Extract_SHA-256("P2PM/data-key/passphrase/v2", k_pw || s_hw)
K_wrap = HKDF-Expand_SHA-256(PRK, "P2PM/data-key/passphrase/v2/wrap-key", 32)
```

Because neither `k_pw` nor `s_hw` alone yields `K_wrap`, a database file copied off the device cannot be brute-forced offline even if an attacker guesses the passphrase. The wrapping AEAD binds the format byte, key-store code, salt, memory cost, and pass count as AAD.

### 3.6. Noise Protocol State Machine (`Noise_KK` and `Noise_NKpsk0`)

The Noise Protocol Framework [16] composes a `CipherState` `(k, n)` inside a `SymmetricState` `(ck, h, cipher)` ([`SymmetricState.cs`](src/P2PMessenger.Core/Noise/SymmetricState.cs)):
- `MixHash(data)`: `h ← BLAKE2b-512(h || data)`.
- `MixKey(ikm)`: `(ck, k_tmp) ← HKDF_BLAKE2b(ck, ikm)`, then `cipher.InitializeKey(k_tmp[0..32])`.
- `MixKeyAndHash(ikm)`: `(ck, h_tmp, k_tmp) ← HKDF_BLAKE2b(ck, ikm)`, then `MixHash(h_tmp)` and `cipher.InitializeKey(k_tmp[0..32])`.
- `EncryptAndHash(pt)`: encrypts `pt` using `h` as AAD, then calls `MixHash(ct)`.
- `Split()`: derives two unidirectional transport cipher keys `(k_{i→r}, k_{r→i}) ← HKDF_BLAKE2b(ck, empty)`.

#### Contact Sessions: `Noise_KK_25519_ChaChaPoly_BLAKE2b`
Implemented in [`KkHandshake.cs`](src/P2PMessenger.Core/Noise/KkHandshake.cs), [`SessionInitiator.cs`](src/P2PMessenger.Core/Sessions/SessionInitiator.cs), and [`SessionResponder.cs`](src/P2PMessenger.Core/Sessions/SessionResponder.cs):

```text
Prologue:     "P2PM/session/v1" || hint_32 || A_i || A_r   (111 bytes)
Pre-messages: -> s_i,   <- s_r
Message 1:    -> e_i, DH(e_i, s_r), DH(s_i, s_r), EncryptAndHash("")   (48 B)
Message 2:    <- e_r, DH(e_r, e_i), DH(e_r, s_i), EncryptAndHash("")   (48 B)
```

- **Security properties:** Mutual authentication (`ss`, `es`, `se`), forward secrecy (`ee`), Key-Compromise Impersonation (KCI) resistance (`es`, `se`), and unknown-key-share prevention (both `Ed25519` identity public keys `A_i, A_r` are hashed into the prologue before Message 1, binding each static `X25519` key to the identity that signed its contact code).
- **Replay-of-Flight-1 mitigation:** Because Message 1 depends only on `e_i, s_i, s_r`, a responder cannot distinguish a replayed Message 1 from a fresh one until Message 2's `e_r` is confirmed. `SessionResponder` therefore withholds session confirmation - and refuses to write or replace an active session - until the initiator's first transport frame decrypts under `k_{i→r}`.
- **Fixed-class padding:** Transport plaintexts are padded with zero bytes to the smallest of four classes (`256`, `1,024`, `4,096`, `16,384` bytes), producing wire frames of `274`, `1,042`, `4,114`, or `16,402` bytes so keep-alives, acknowledgements, and short messages up to 220 bytes are indistinguishable in size.

#### One-Time PC Copy Sessions: `Noise_NKpsk0_25519_ChaChaPoly_BLAKE2b`
Implemented in [`NkPsk0Handshake.cs`](src/P2PMessenger.Core/Noise/NkPsk0Handshake.cs):

```text
Prologue:     "P2PM/pc-copy/v1" || pairingCodeBytes
Pre-message:  <- s_r   (PC's fresh one-time X25519 key)
Message 1:    -> MixKeyAndHash(psk), e_i, DH(e_i, s_r), EncryptAndHash("")   (48 B)
Message 2:    <- e_r, DH(e_r, e_i), EncryptAndHash("")                       (48 B)
```

Injecting the 256-bit QR pre-shared key via `psk0` before `e, es` authenticates the scanning phone without requiring mutual contact codes, provides forward secrecy via `ee`, and adds symmetric post-quantum confidentiality for the transfer. Transport frames use five padding classes (`256` to `32,768` bytes).

### 3.7. Group Cryptographic Composition: Encrypt-then-Sign and Epoch Rotation

Group chats must allow any member to relay missed messages to another member across intermittent connectivity without being able to forge or alter messages. [`GroupMessage.cs`](src/P2PMessenger.Core/Groups/GroupMessage.cs) therefore uses **Encrypt-then-Sign**:

1. **Authenticated Encryption under the epoch group key `K_{group, e}`:** With a fresh 24-byte random nonce `N` and `AAD = "P2PM/group-text/v1" || groupId || e || A_author`:

```text
C = XChaCha20-Poly1305.Enc(K_{group, e}, N, AAD, M)
```

2. **Ed25519 Signature over the encrypted envelope:**

```text
σ = Ed25519.Sign(sk_author, "P2PM/group-message/v1" || groupId || e || A_author || N || C)
```

Encrypt-then-Sign lets every recipient and relaying member verify the author's membership, epoch, and signature *before* invoking AEAD decryption, and store/forward the signed envelope byte-for-byte. Unlike one-to-one Noise KK messages (which use symmetric AEAD and are deniable between the two peers), group messages and [`GroupAcknowledgement`](src/P2PMessenger.Core/Groups/GroupAcknowledgement.cs) confirmations carry verifiable `Ed25519` origin signatures so relayed delivery proofs cannot be forged by dishonest group members.

When a member leaves or is removed by the group's current authority (`AuthorityKey`), the authority generates a fresh uniform 256-bit key `K_{group, e+1}`, signs an ascending epoch record [`GroupRecord`](src/P2PMessenger.Core/Groups/GroupRecord.cs) containing `BLAKE2b-256("P2PM/group-key-check/v1" || K_{group, e+1})`, and distributes [`GroupUpdate`](src/P2PMessenger.Core/Groups/GroupUpdate.cs) exclusively over pairwise Noise KK sessions to remaining active members, while removed members receive a keyless signed [`GroupRemoved`](src/P2PMessenger.Core/Groups/GroupRemoved.cs) notice. This enforces post-departure confidentiality across epochs: departed members retain read-only access to earlier epochs stored on their device but cannot decrypt any message written in epoch `e + 1` or later.

---

## 4. Cryptographic System Architecture and Key Management

### 4.1. System Cryptographic Architecture

P2PMessenger enforces strict layered isolation so that all cryptographic protocol state machines live in [`P2PMessenger.Core`](src/P2PMessenger.Core) with zero network, file-system, or platform-API dependencies - verified automatically by [`CoreLayerTests.cs`](tests/P2PMessenger.Core.Tests/Architecture/CoreLayerTests.cs) and [`ProjectFileTests.cs`](tests/P2PMessenger.Integration.Tests/Architecture/ProjectFileTests.cs). Transport sockets, encrypted SQLite persistence, and OS key stores sit in separate outer layers that consume `Core`'s strict byte-in/byte-out interfaces without exposing private key material to UI views, logs, or unauthenticated network callers.

```mermaid
flowchart TB
    subgraph Heads["Platform Heads and Shared UI"]
        UI["P2PMessenger.UI (Avalonia MVVM: QR scan/render, fingerprint comparison, lock overlay)"]
        Desk["P2PMessenger.Desktop (Windows DPAPI, Linux Secret Service)"]
        Andr["P2PMessenger.Android (Android Keystore StrongBox/TEE, foreground service)"]
    end

    subgraph App["Application Layer (P2PMessenger.Application)"]
        Orch["Messenger Orchestration (ContactBook, ChatLog, GroupBook, GroupChats, Outbox, PcCopyService, AppLock)"]
    end

    subgraph Core["Zero-I/O Cryptographic Core (P2PMessenger.Core on NSec / libsodium 1.0.22)"]
        Id["Identity & Contact Codes (Ed25519 sign, SHA3-256 .onion, BLAKE2b-256 30-digit fingerprints)"]
        Noise["Noise State Machines (Noise_KK for peers, Noise_NKpsk0 for PC copy, 4/5-class padding)"]
        Grp["Group Crypto (XChaCha20-Poly1305 Encrypt-then-Ed25519-Sign, signed acks & epoch rotation)"]
        DiscCore["Private Discovery & Hints (HKDF-SHA-256 pairwise keys, BLAKE2b-128 hints & 32-slot beacons)"]
    end

    subgraph Transport["Network Transport Layer (P2PMessenger.Transport)"]
        Lan["LAN UDP 45821 & Random TCP 49152-65535 (admission limits, silent stranger refusal)"]
        Tor["Tor v3 Runtime (cookie-auth control port, Unix socket / loopback onion, SOCKS5 circuit isolation)"]
        CopyTx["One-Time PC Copy TCP Listener (closes immediately after first authenticated phone)"]
    end

    subgraph Storage["Encrypted Persistence Layer (P2PMessenger.Storage)"]
        Rec["RecordKeys & PassphraseKeyWrap (HKDF-SHA-256, per-record XChaCha20-Poly1305 AAD, BLAKE2b-256 lookup MACs, Argon2id)"]
        Db["SQLite Database (STRICT tables, secure_delete ON, WAL truncation, fail-closed load)"]
    end

    UI --> Orch
    Desk -- "IKeyProtector (DPAPI / Secret Service)" --> Orch
    Andr -- "IKeyProtector (AES-256-GCM StrongBox/TEE)" --> Orch
    Orch --> Id
    Orch --> Noise
    Orch --> Grp
    Orch --> DiscCore
    Orch --> Lan
    Orch --> Tor
    Orch --> CopyTx
    Orch --> Rec
    Rec --> Db
    Lan -. "274 B UDP beacons & Noise_KK TCP frames" .-> Peer["Remote Peer Devices"]
    Tor -. "Noise_KK inside Tor v3 onion circuits" .-> Peer
    CopyTx -. "Noise_NKpsk0 local Wi-Fi transfer (no private keys)" .-> PC["User PC Archive"]
```

Cryptography is applied at six distinct architectural boundaries:

1. **Identity & Contact Exchange (`P2PMessenger.Core/Identity`, `Contacts`):** Three independent keys are generated locally; the `Ed25519` identity key signs the contact code (`P2PM/contact-code/v1`), `SHA3-256` computes the Tor v3 `.onion` checksum, and `BLAKE2b-256` derives 30-digit human-comparable fingerprints.
2. **Private Local-Network Discovery (`P2PMessenger.Core/Discovery`, `Transport/Discovery`):** Pairwise `HKDF-SHA-256` announcement keys populate randomized 8-byte `BLAKE2b-128` slots inside fixed 274-byte UDP beacons carrying no names, keys, or contact lists.
3. **Peer-to-Peer Sessions (`P2PMessenger.Core/Noise`, `Sessions`, `Transport/Connections`, `Tor`):** Every inbound connection is screened in constant time via a 32-byte `BLAKE2b-128` connection hint before any key agreement runs; authenticated contacts complete `Noise_KK_25519_ChaChaPoly_BLAKE2b` over LAN TCP or Tor v3 onion circuits with 4-class frame padding.
4. **Small-Group Messaging & Membership (`P2PMessenger.Core/Groups`, `Application/Groups`):** Group messages are encrypted under a per-epoch 256-bit `GroupKey` (`XChaCha20-Poly1305`) and signed with the author's `Ed25519` identity key; signed `GroupAcknowledgement` receipts, signed `GroupLeave` handovers, and epoch-rotating `GroupUpdate` / keyless `GroupRemoved` notices enforce integrity across offline multi-hop relaying.
5. **Read-Only PC Copy (`P2PMessenger.Core/Copy`, `Transport/Copy`, `Application/Copy`):** A QR-only one-time pairing code (`P2PMC1-`) bootstraps `Noise_NKpsk0_25519_ChaChaPoly_BLAKE2b` over local Wi-Fi, transferring only message history and one-way `BLAKE2b-256` origin hashes with zero private keys on the wire.
6. **Data-at-Rest Protection (`P2PMessenger.Storage/Protection`, `Desktop/KeyStores`, `Android/KeyStores`):** Every sensitive SQLite column is sealed individually with `XChaCha20-Poly1305` bound via AAD to its table, column, and row key, indexed by keyed `BLAKE2b-256` MACs, under a master `DataKey` wrapped by the OS key store and optional `Argon2id` passphrase.

### 4.2. Key Hierarchy and Key Lifecycle Management

```mermaid
flowchart LR
    subgraph DeviceRoot["Long-Term Device Secrets (Created on Identity Setup)"]
        KS["KeySet (97 B encrypted in identity.key_set_enc)"]
        IdK["Ed25519 Identity Key (32 B seed)"]
        StK["X25519 Static Key (32 B)"]
        OnK["Ed25519 Onion Key (32 B seed)"]
        KS --> IdK
        KS --> StK
        KS --> OnK
    end

    subgraph StorageRoot["Local Storage Key Hierarchy"]
        OS["OS Keystore (DPAPI / Secret Service / Android Keystore AES-256-GCM)"]
        PW["Optional Passphrase -> Argon2id (64 MiB, 3 passes)"]
        DK["256-bit Random DataKey"]
        RK["RecordKey (XChaCha20-Poly1305 per-record AEAD)"]
        LK["LookupKey (BLAKE2b-256 lookup MACs)"]
        OS --> DK
        PW --> DK
        DK -- "HKDF-SHA-256 (P2PM/storage/v1)" --> RK
        DK -- "HKDF-SHA-256 (P2PM/storage/v1)" --> LK
    end

    subgraph Ephemeral["Session, Group & Pairing Keys"]
        PK["PairwiseKeys (HKDF-SHA-256 -> HintKey & AnnouncementKey)"]
        NK["Noise_KK Ephemeral X25519 & Unidirectional Transport Keys"]
        GK["GroupKey per Epoch (256-bit XChaCha20-Poly1305)"]
        PC["One-Time PC Copy Ephemeral X25519 + 256-bit PSK -> Noise_NKpsk0"]
        TorK["Expanded 64 B ED25519-V3 Key (RAM only via ADD_ONION)"]
    end

    StK -- "X25519 with Contact Static Key" --> PK
    StK -- "Noise_KK (e, es, ss / e, ee, se)" --> NK
    IdK -- "Ed25519 Sign & Noise Prologue Binding" --> NK
    IdK -- "Ed25519 Sign Envelopes & Acks" --> GK
    OnK -- "SHA-512 Clamped Expansion" --> TorK
    RK -- "Seals KeySet, GroupKeys, Messages, Copied Chats" --> KS
```

| Key Class | Generation | Storage / Protection | Distribution | Rotation / Lifetime | Destruction & Zeroization |
| --- | --- | --- | --- | --- | --- |
| Identity (`Ed25519`), Static (`X25519`), Onion (`Ed25519`) ([`KeySet.cs`](src/P2PMessenger.Core/Identity/KeySet.cs)) | `libsodium` CSPRNG on identity creation | Exported as 97 B, sealed in `identity.key_set_enc` under `RecordKey`; kept in locked-memory `NSec.Key` objects at runtime | Public keys only inside signed `ContactCode`; onion secret expanded in memory and passed to `tor` via `ADD_ONION` (never written to `tor`'s directory) | Lifetime of identity (reinstall creates a new identity requiring fresh code exchange) | `NSec.Key.Dispose()`, temporary export buffers cleared via `CryptographicOperations.ZeroMemory`, DB erased under `secure_delete` |
| Pairwise Hint & Announcement Keys ([`PairwiseKeys.cs`](src/P2PMessenger.Core/Sessions/PairwiseKeys.cs)) | Derived via `X25519` + `HKDF-SHA-256` (`P2PM/pairwise/v1`) | Held in `NSec.Key` in RAM only; never stored on disk | Never transmitted (independently derived by both peers) | Recomputed on load for each added contact | Disposed on contact removal or shutdown; PRK zeroed immediately after expand |
| Noise Session Keys ([`KkHandshake.cs`](src/P2PMessenger.Core/Noise/KkHandshake.cs), [`CipherState.cs`](src/P2PMessenger.Core/Noise/CipherState.cs)) | Fresh ephemeral `X25519` per handshake; transport keys from `Split()` | Pinned buffers & `NSec.Key` in RAM only | Ephemeral public keys only (48 B flights) | Single TCP or Tor session; nonce strictly capped below `2^64 - 1` | Disposed & zeroed immediately on close, timeout, or any authentication/parse failure |
| Group Epoch Key ([`GroupKey.cs`](src/P2PMessenger.Core/Groups/GroupKey.cs)) | 32 random bytes per epoch generated by group authority | Sealed per `(group_id, epoch)` in `group_key.key_enc` with AAD binding | Sent exclusively inside pairwise `Noise_KK` sessions (`GroupInvitation`, `GroupUpdate`) to active members only | Rotated to a fresh 256-bit key on every member removal or leave (`epoch e → e + 1`) | Old epoch keys excluded from new sends/pass-on; deleted on "Delete all data" |
| PC Copy Pairing Keys ([`CopyPairingCode.cs`](src/P2PMessenger.Core/Copy/CopyPairingCode.cs), [`CopyListener.cs`](src/P2PMessenger.Transport/Copy/CopyListener.cs)) | Fresh one-time `X25519` key pair + 32-byte random PSK | RAM only; rendered strictly as a QR code (never placed on clipboard) | Scanned optically from PC screen to phone camera | Single transfer; listening TCP port closes immediately upon first authenticated phone | Disposed when transfer ends or "Receive a copy" screen closes |
| Database `DataKey` & `RecordKeys` ([`RecordKeys.cs`](src/P2PMessenger.Storage/Protection/RecordKeys.cs), [`PassphraseKeyWrap.cs`](src/P2PMessenger.Storage/Protection/PassphraseKeyWrap.cs)) | 32 random bytes (`RandomNumberGenerator`) on DB creation; split via `HKDF-SHA-256` into `RecordKey` and `LookupKey` | Wrapped in `data_key.wrapped_key` via DPAPI ([`DpapiKeyProtector.cs`](src/P2PMessenger.Desktop/KeyStores/DpapiKeyProtector.cs)), Linux Secret Service ([`SecretServiceKeyProtector.cs`](src/P2PMessenger.Desktop/KeyStores/SecretServiceKeyProtector.cs)), Android Keystore StrongBox→TEE ([`AndroidKeystoreKeyProtector.cs`](src/P2PMessenger.Android/KeyStores/AndroidKeystoreKeyProtector.cs)), or Format 1/2 `Argon2id` wrap | Never leaves device | `DataKey` persists across passphrase changes (rewrapped with fresh salt & nonce); Format 2 combines `Argon2id` + keystore share | `PRAGMA secure_delete = ON`, `PRAGMA wal_checkpoint(TRUNCATE)`, `ForgetAsync` deletes Secret Service / Android Keystore keys on wipe or re-wrap (note: Windows DPAPI retains no separate key to delete on flash media) |

### 4.3. Security Assumptions and Trust Boundaries

| Category | Documented Assumption or Boundary | Security Consequence |
| --- | --- | --- |
| **Endpoint OS & RNG integrity** | The operating system kernel, hardware RNG, and platform key store on the user's own device are uncompromised. | Malware running as the same OS user can query DPAPI/Secret Service (without a passphrase) or inspect process memory while unlocked. |
| **Out-of-band key verification** | Users either scan QR codes physically in person or compare 30-digit fingerprints over a separate voice/in-person channel when exchanging codes remotely. | If both users skip fingerprint comparison on a compromised relay messenger, an active MITM can substitute keys; scanning a remotely sent QR image from another screen cannot be distinguished by the camera from an in-person scan. |
| **Passphrase strength & memory residency** | Optional passphrases require at least 12 Unicode code points (NFKC) with no upper limit; locking hides the UI while keeping the messenger active in RAM so background messages continue arriving. | A weak 12-character passphrase is vulnerable to offline guessing on Format 1 (no-keystore) devices; while locked, keys remain in process memory. Managed .NET passphrase `string` instances and Java `byte[]` buffers handed to Android Keystore remain in GC memory until collected. |
| **Trusted group membership** | Every current group member legitimately holds the epoch `GroupKey` and all messages of that epoch. | A dishonest member cannot forge another member's messages or delivery receipts, but can disclose messages they legitimately received or withhold pass-on messages. |
| **Local database structural metadata** | SQLite schema integrity relies on encrypted `_enc` values and `_mac` lookup columns; structural columns (`contact.key_checked`, `contact.added_via`, `message_delivery.state`, row counts) remain plain integers. | An attacker with file-system read/write access learns conversation/message counts and could roll back the entire database file to an older snapshot or toggle unauthenticated plain flags without tripping record AEAD. |
| **Explicit out-of-scope boundaries** | No protection is claimed against a state-level adversary performing global Tor traffic correlation, against rooted/compromised devices, against coerced/forced device unlocks, or for per-message Double Ratchet post-compromise secrecy inside a single session or group epoch. | Documented transparently in user-facing UI texts ("key checked by you", never "identity verified"; no "read" receipts) and threat boundaries below. |

### 4.4. Cryptographic Dependencies and Supply-Chain Verification

P2PMessenger minimizes its cryptographic attack surface to a single native primitive library (`libsodium` via `NSec.Cryptography`) plus native OS key stores and a pinned Tor binary bundle, with all NuGet package versions centrally pinned in [`Directory.Packages.props`](Directory.Packages.props) and lock files (`packages.lock.json`):

| Dependency | Pinned Version | License | Cryptographic Role | Verification & Supply-Chain Controls |
| --- | --- | --- | --- | --- |
| `NSec.Cryptography` (`libsodium` 1.0.22) | `26.4.0` | MIT / ISC | All software primitives: `Ed25519`, `X25519`, `ChaCha20-Poly1305`, `XChaCha20-Poly1305`, `BLAKE2b`, `SHA3-256`, `SHA-256`, `SHA-512`, `HKDF-SHA-256`, `Argon2id` | Exact lock-file hashes (`--locked-mode`), NSec runtime libsodium version check, 16 KB Android ELF alignment check (`arm64-v8a`, `x86_64`, `armeabi-v7a`) |
| `System.Security.Cryptography.ProtectedData` | `11.0.0` | MIT | Windows DPAPI (`CurrentUser`, domain entropy `P2PM/data-key/dpapi/v1`) | Official .NET package, CI vulnerability scan |
| `Tmds.DBus.Protocol` | `0.95.2` | MIT | Managed D-Bus session client for Linux Freedesktop Secret Service | Managed C# (no extra native library), CI vulnerability scan |
| Android Keystore (`Android.Security.Keystore`) | Android API 26+ | Apache-2.0 (AOSP) | Non-exportable StrongBox / TEE `AES-256-GCM` wrapping of `DataKey` / share | Backup and device-to-device transfer disabled via [`AndroidManifest.xml`](src/P2PMessenger.Android/Properties/AndroidManifest.xml) and [`data_extraction_rules.xml`](src/P2PMessenger.Android/Resources/xml/data_extraction_rules.xml) |
| Tor Expert Bundle (`tor` 0.4.9.16) | `16.0.1` (Desktop) / `16.0.2` (Android) | 3-clause BSD | Tor v3 onion service publishing & SOCKS5 onion routing | [`tools/get-tor.ps1`](tools/get-tor.ps1) verifies OpenPGP signature against Tor Browser Developers key `EF6E286DDA85EA2A4BA7DE684E2C6E8793298290` **and** pinned per-platform SHA-256 digest before extraction; `pluggable_transports` and `tor-gencert*` excluded from builds |
| CI & Release Pipeline | SHA-pinned Actions | - | Automated builds, vulnerability audits, and artifact signing | `dotnet list package --vulnerable --include-transitive` fails CI on any finding; full notices in [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt); releases publish signed Android APK, `signing-certificate-sha256.txt`, and `SHA256SUMS.txt` |

---

## 5. Justification of Cryptographic Choices

### 5.1. Satisfaction of Core Security Requirements

| Security Property | How P2PMessenger Achieves It | Design Rationale |
| --- | --- | --- |
| **Confidentiality** | `Noise_KK` (`ChaCha20-Poly1305`) for 1-to-1 and transport-layer group frames; `XChaCha20-Poly1305` under per-epoch `GroupKey` for group envelopes; `Noise_NKpsk0` for PC copy; per-record `XChaCha20-Poly1305` under `DataKey` + OS keystore / `Argon2id` for SQLite at rest; Tor v3 onion circuits for internet routing. | Layered end-to-end encryption ensures neither LAN observers, ISPs, Tor relays, nor anyone copying database files can read message content, contact lists, or keys. |
| **Integrity** | 128-bit Poly1305 / GCM AEAD tags on every wire frame, group envelope, key wrap, and SQLite column; strict AAD binding (`table \|\| column \|\| rowKey`, plus `written_by_owner` bit in PC-copy rows); `BLAKE2b-256` lookup MAC verification on DB open; fail-closed startup load. | Every single-bit modification, truncation, extension, or cross-row/cross-column relocation is rejected immediately-closing network sessions silently or surfacing a damaged-storage error on open. |
| **Authentication** | Mutual static+ephemeral `Noise_KK` (`ss`, `es`, `se`) with both `Ed25519` identity keys bound in the 111-byte prologue; constant-time `BLAKE2b-128` connection hints rejecting strangers silently before key agreement; one-time QR X25519 pubkey + 256-bit PSK in `Noise_NKpsk0`. | Eliminates unauthenticated contact requests, prevents unknown-key-share attacks, and ensures PC copy pairs exclusively with the scanning phone. |
| **Non-Repudiation vs. Deniability** | **1-to-1 chats:** Symmetric `Noise_KK` AEAD only (deliberately **deniable** between the two peers). **Groups:** `Ed25519` signatures on `GroupRecord`, `GroupMessage`, `GroupAcknowledgement`, `GroupLeave`, and `GroupRemoved` (deliberately **non-repudiable** origin authentication). | Separating the two models matches real-world messaging security: private 1-to-1 conversations should not produce cryptographically exportable proof to third parties, whereas offline multi-hop group relaying and relayed delivery receipts *require* verifiable third-party signatures so dishonest members cannot forge messages or false "received" states. |
| **Replay & Metadata Resistance** | Strict 64-bit Noise nonce counters; persisted `seen_message` keyed MACs across restarts; per-sender sequence numbers; 4/5 fixed padding classes; randomized 274-byte pairwise-slot LAN beacons; random per-start TCP ports (`49152-65535`); fresh Tor circuits per dial attempt via random SOCKS5 usernames. | Stops in-session and cross-session message replay while concealing message type, short-text lengths, and contact identities from passive local observers. |

### 5.2. Threat Model and Adversarial Capabilities

#### Adversary Classes

| Adversary Class | Capabilities | In Scope? |
| --- | --- | :---: |
| **Local-network stranger** | Passive sniffing, active spoofing, replay, and connection/UDP flooding on a shared Wi-Fi network or phone hotspot. | Yes |
| **Internet path observer** | Passive traffic inspection, active tampering, or Tor blocking by an ISP or transit network. | Yes |
| **Stolen / lost / inspected device attacker** | Offline access to copied storage files (`messenger.db`, `-wal`, `-shm`, `-journal`) or physical access to a locked device. | Yes (except forced unlock) |
| **Contact-exchange MITM** | Intercepts and replaces contact codes sent over an untrusted third-party channel (e.g., another messenger). | Yes |
| **Dishonest or removed group member** | Attempts to forge group messages, fabricate delivery confirmations, send conflicting member lists, remove members without authority, or read post-removal messages. | Yes |
| **State-level adversary** | Global traffic correlation across Tor, device seizure with coerced unlock, or OS/kernel compromise. | No (explicitly out of scope) |

#### Threat-to-Mitigation Matrix

| Threat | Adversary Class | Cryptographic & Protocol Mitigation | Residual Risk |
| --- | --- | --- | --- |
| Swapped key during contact exchange | Contact-exchange MITM | Contact codes are signed by `Ed25519` (`P2PM/contact-code/v1`); both `Ed25519` identity keys enter the `Noise_KK` prologue; in-person QR scan marks "key checked by you" while remote text/file/image codes stay "key not compared" with 30-digit independent fingerprint pairs. | Users may skip fingerprint comparison; a remotely sent QR image scanned from another screen looks like an in-person scan to the camera; a channel observer learns the `.onion` address. |
| Unknown caller or connection / UDP flooding | Local-network stranger, Internet observer | `ConnectionHint` (`BLAKE2b-128`) refuses strangers silently with 0 bytes returned; strict pending-connection and per-second rate limits (`AdmissionControl`), 5 s hint / 10 s handshake timeouts (10 s / 20 s over Tor), 100/s overall & 10/s per-IP UDP discovery screening, and immediate PC-copy port close with `32 MiB` / `100,000`-message cap. | Flooding from many sources can saturate overall pending slots over Tor or delay LAN discovery screening while active. |
| Reading messages on the network | Local-network stranger, Internet observer | End-to-end `Noise_KK` and `Noise_NKpsk0` (`ChaCha20-Poly1305`) with 4/5 fixed padding classes; disposed `CipherState` fails closed and never leaks plaintext. | Frame counts, timing, and coarse size classes above 220 bytes remain observable on LAN. |
| Modifying, replaying, or reordering messages | Local-network stranger, Internet observer, Dishonest member | AEAD authentication tags, strict Noise nonce monotonicity, persisted `seen_message` MACs in the same DB transaction as message storage, Encrypt-then-Sign group envelopes, and single-bit fail-closed parsers across all wire and storage formats. | None for undetected modification or replay. |
| Learning who talks to whom on LAN | Local-network stranger | Unlinked 32-byte `ConnectionHint` per session; fixed 274-byte UDP announcements with 32 randomized 8-byte `BLAKE2b-128` pairwise slots; random listening TCP port per start; Tor sessions supersede LAN sessions when internet is available. | Observers still see UDP 45821 presence, cleartext TCP listening port, and fixed handshake sizes (82 B / 50 B); replaying a recorded announcement can probe whether a device knows the sender. |
| Internet metadata tracking or Tor blocking | Internet observer, State-level adversary | Bundled, signature-pinned Tor v3 onion services (`ADD_ONION` in memory, Unix socket on Linux/Android); random SOCKS5 username per attempt forces fresh circuits; clear UI status on Tor failure; optional Tor off-switch. | ISP sees Tor usage while enabled; Tor pluggable bridges are out of Release 1 scope; Tor guard/directory cache stays in app data until "Delete all data". |
| Reading stolen or copied local storage, waiting messages, or PC copy | Stolen-device attacker | Per-record `XChaCha20-Poly1305` with table/column/row AAD, Format 2 hybrid `Argon2id` + OS keystore share (DPAPI / Secret Service / Android Keystore StrongBox→TEE), `secure_delete` + WAL truncation, Android backup & device-transfer disabled, zero private keys in PC copy. | Without a passphrase, anyone who unlocks the OS can open the app; keys stay in RAM while screen-locked; Format 1 (no keystore) allows offline `Argon2id` guessing; Windows DPAPI cannot cryptographically erase old flash blocks; structural counts and plain flags remain visible. |
| Message text leaked on locked phone screen | Stolen-device attacker | Notification previews off by default; lock screen displays only a generic "New message" notice without sender or text regardless of Android lock-screen sensitivity settings. | When previews are enabled by the user, message text appears in the unlocked notification shade. |
| Group member misusing rights or forging messages | Dishonest group member | Signed `GroupRecord` hashes detect split-view member lists before anyone can write; Encrypt-then-Sign verifies author signature & membership before decryption; single-authority removal (`AuthorityKey`) with signed handover proofs prevents split-brain removals; summary rate limiting prevents amplification. | Dishonest members can withhold messages or repeat summaries up to rate limits; current admin can unilaterally remove active members. |
| Removed member reading new group messages | Removed group member | Immediate epoch rotation (`e → e + 1`) with a fresh 256-bit `GroupKey` sent only to active members (`GroupUpdate`), keyless `GroupRemoved` notice, and strict active-member/epoch filtering in outbox and pass-on. | Messages from prior epochs remain read-only on the removed member's device until locally deleted. |
| Contact key change / reinstall impersonation | Contact-exchange MITM | Changed keys fail `ConnectionHint` and are refused silently like strangers; importing a new code surfaces explicit key-change warnings requiring user confirmation and comparison. | Users may skip fingerprint comparison. |
| Forged relayed group delivery states | Dishonest group member | Group delivery marks a member "Received" strictly upon verifying an `Ed25519`-signed `GroupAcknowledgement` from that member (unsigned type-2 acks are ignored); relayed acks are anchored to held incoming messages to prevent DB flooding. | A dishonest intermediary can withhold another member's relayed acknowledgement. |
| Traffic correlation, rooted device, forced unlock | State-level adversary | Explicitly out of scope; documented transparently without overclaiming. | Full exposure under coerced unlock or compromised OS. |

### 5.3. Performance, Memory, Bandwidth, and Energy Considerations

Cryptographic parameters were tuned jointly for desktop x64 and resource-constrained Android devices operating on battery, hotspots, and Tor circuits:

| Dimension | Cryptographic Choice | Resource Trade-Off & Rationale |
| --- | --- | --- |
| **Handshake & CPU cost** | 1-RTT `Noise_KK` + ARX `ChaCha20-Poly1305` on `libsodium` | Keeping `NSec.Key` objects minimal per session avoids excessive locked-memory page allocations while maintaining millisecond-scale handshakes and microsecond-scale frame AEAD-orders of magnitude smaller than LAN or Tor network round-trip latency. |
| **Unknown-caller screening** | `O(N)` keyed `BLAKE2b-128` `ConnectionHint` (16 B MAC per contact) | Avoids `O(N)` `X25519` trial decryptions on every stranger connection, cutting CPU work by ~500× for unknown callers and protecting mobile battery under connection floods. |
| **Bandwidth & Tor cell efficiency** | 4 fixed padding classes (`256`, `1,024`, `4,096`, `16,384` B; 5 up to `32,768` B for PC copy) | The 274-byte wire frame fits inside a single 498-byte Tor relay cell while unifying keep-alives, acknowledgements, and short texts (≤ 220 B)-avoiding the 16 KiB-per-acknowledgement bandwidth penalty of uniform maximum padding over hotspots and Tor. |
| **Memory & mobile unlock time** | `Argon2id` at `64 MiB`, `3` passes, `1` lane | Stays safely within Android 8+ memory limits and unlocks in under 1 second on mobile hardware, avoiding the multi-second stalls or OOM risk of 256 MiB-1 GiB profiles while remaining expensive for offline attackers. |
| **Storage load & PC-copy memory** | Full fail-closed startup decryption; PC copy bounded to `100,000` msgs / `32 MiB` UTF-8 | Decrypting all records on startup catches database tampering immediately at negligible cost for small-group histories; bounding PC-copy memory and capping initial receive-list preallocation to `1,024` prevents peer-triggered OOM DoS. |
| **Battery & background delivery** | Android Keystore key usable while locked (`SetUserAuthenticationRequired(false)`) | Allows Android's `connectedDevice` foreground service to open encrypted storage and receive messages with the screen off using battery-optimization exemption rather than holding continuous CPU wake locks. |

### 5.4. Compliance with Cryptographic and Security Standards

P2PMessenger aligns with international cryptographic standards from NIST, ISO/IEC, IETF/IRTF, the Tor Project, and OWASP MASVS:

| Standard Body | Standard / Specification | Scope & How P2PMessenger Complies |
| --- | --- | --- |
| **NIST** | FIPS 197 [10] & SP 800-38D [11] | Hardware-backed `AES-256-GCM` with 96-bit hardware-generated random IV and 128-bit authentication tag in Android Keystore StrongBox/TEE. |
| **NIST** | FIPS 202 [12] & FIPS 180-4 [13] | `SHA3-256` for Tor v3 `.onion` checksums; `SHA-256` for `HKDF-SHA-256` and artifact digests; `SHA-512` for RFC 8032 / Tor seed expansion. |
| **NIST** | SP 800-57 Part 1 Rev. 5 [14] | ≥128-bit security strength across all symmetric (256-bit keys) and asymmetric (`Curve25519` / `Ed25519`) algorithms; strict key separation by purpose across identity, static, onion, pairwise, storage, and group keys. |
| **NIST** | SP 800-186 [15] | Standardized elliptic-curve domain parameters for `Curve25519` (`X25519`) and `Ed25519`. |
| **NIST** | SP 800-63B [26] | Passphrase policy requires ≥12 Unicode code points with no arbitrary character-composition rules, no upper-length truncation, and NFKC Unicode normalization prior to `Argon2id`. |
| **NIST** | FIPS 203 [17] (Outlook) | Post-quantum `ML-KEM` is documented as a future hybrid upgrade path for `Noise_KK` once standardized in `libsodium`/`NSec`; symmetric keys already retain ≥128-bit post-quantum security. |
| **ISO/IEC** | ISO/IEC 19772 [27] | Authenticated Encryption with Associated Data (AEAD) applied universally across wire frames, group envelopes, and local storage records. |
| **ISO/IEC** | ISO/IEC 14888-3 [28] | Discrete-logarithm / Edwards-curve digital signatures (`Ed25519`) with deterministic nonces and strict canonical scalar validation. |
| **ISO/IEC** | ISO/IEC 10118-3 [29] | Dedicated cryptographic hash functions (`SHA-256`, `SHA-512`, `SHA3-256`) with broken legacy digests (`MD5`, `SHA-1`) excluded. |
| **ISO/IEC** | ISO/IEC 11770-3 [30] | Asymmetric elliptic-curve key agreement (`X25519`) with ephemeral forward secrecy and domain-separated key derivation. |
| **IETF / IRTF** | RFC 7748 [1], RFC 8032 [2], RFC 8439 [3], `draft-irtf-cfrg-xchacha-03` [4], RFC 7693 [5], RFC 5869 [6], RFC 2104 [7], RFC 9106 [8], RFC 4648 [9] | Exact conformance verified by standard known-answer test vectors and independent Python cross-implementations. |
| **Protocol / Mobile** | Noise Rev. 34 [16], Tor `rend-spec-v3` [21], OWASP MASVS v2.1 [25] | Full conformance to `Noise_KK` / `Noise_NKpsk0` and Tor v3 onion addressing; satisfies `MASVS-CRYPTO` (audited library, purpose-separated keys), `MASVS-STORAGE` (Keystore-wrapped DB, no cloud/device backup, zero clipboard exposure for PC-copy PSK, zero secrets in logs), `MASVS-NETWORK` (E2EE + pinned Tor), and `MASVS-PLATFORM` (minimal permissions, single exported activity). |

**Note on FIPS vs. IETF/CFRG primitives:** Where hardware key stores mandate FIPS primitives (Android Keystore `AES-256-GCM`) or external protocols require them (Tor `SHA3-256`), P2PMessenger uses FIPS-approved algorithms directly. For software transport, storage AEAD, fast MACs, and password hashing, P2PMessenger selects IETF/CFRG primitives (`ChaCha20-Poly1305`, `XChaCha20-Poly1305`, `BLAKE2b`, `Argon2id`)-the same modern baseline adopted by Signal, WireGuard, and Briar-to guarantee constant-time software execution across ARMv7/ARM64/x64 CPUs, 192-bit random-nonce safety, and memory-hard passphrase protection outside FIPS-140-mandated government environments.

---

## 6. Implementation Quality and Real-World Limitations

### 6.1. Defensive Cryptographic Engineering

All 96 cryptographic and key-store source files across `P2PMessenger.Core`, `P2PMessenger.Storage/Protection`, `P2PMessenger.Desktop/KeyStores`, and `P2PMessenger.Android/KeyStores` follow strict defensive coding invariants verified by compiler analyzers and automated tests:

| Defensive Invariant | Verification & Code Evidence |
| --- | --- |
| **No broken or legacy algorithms** | Zero occurrences of `MD5`, `SHA1`, `DES`, `TripleDES`, `RC2`, `Rijndael`, `ECB`, or `CBC` anywhere in `src/`. All software primitives originate from `libsodium` 1.0.22 via `NSec.Cryptography` 26.4.0. |
| **CSPRNG exclusively** | Every key, nonce, salt, message ID, group ID, and discovery slot shuffle uses `libsodium`'s RNG or `System.Security.Cryptography.RandomNumberGenerator` (`0` uses of `System.Random` in cryptographic or key-store code). |
| **Constant-time verification** | Secret-dependent tag and key comparisons run in constant time via `MacAlgorithm.Blake2b_128.Verify` ([`ConnectionHint.cs`](src/P2PMessenger.Core/Sessions/ConnectionHint.cs)) and `CryptographicOperations.FixedTimeEquals` ([`Announcement.cs`](src/P2PMessenger.Core/Discovery/Announcement.cs), [`RecordKeys.cs`](src/P2PMessenger.Storage/Protection/RecordKeys.cs), [`GroupRecord.cs`](src/P2PMessenger.Core/Groups/GroupRecord.cs), [`GroupInvitation.cs`](src/P2PMessenger.Core/Groups/GroupInvitation.cs), [`GroupUpdate.cs`](src/P2PMessenger.Core/Groups/GroupUpdate.cs)). |
| **Explicit sensitive-memory clearing** | Temporary key, plaintext, PRK, shared-secret, and HMAC buffers are wiped in `finally` blocks via `CryptographicOperations.ZeroMemory` across Core, Storage, Desktop, and Android key stores; long-lived keys reside in locked-memory `NSec.Key` objects; handshake chaining keys use pinned arrays wiped on disposal ([`SymmetricState.cs`](src/P2PMessenger.Core/Noise/SymmetricState.cs)). |
| **Fail-closed state machines & strict parsing** | A disposed [`CipherState.cs`](src/P2PMessenger.Core/Noise/CipherState.cs) refuses encryption and decryption instead of falling back to plaintext; nonce counters stop before `2^64 - 1`; binary parsers validate exact lengths before allocating and return `false` without throwing; startup database loading decrypts and MAC-checks every stored record before opening ([`DatabaseLocalData.cs`](src/P2PMessenger.Application/LocalData/DatabaseLocalData.cs)). |
| **Layer isolation & zero-secret logging** | `P2PMessenger.Core` performs zero I/O or platform calls, enforced by [`CoreLayerTests.cs`](tests/P2PMessenger.Core.Tests/Architecture/CoreLayerTests.cs) and [`ProjectFileTests.cs`](tests/P2PMessenger.Integration.Tests/Architecture/ProjectFileTests.cs). Structured JSON-lines logs write only plain metadata and exception type names - verified to contain zero keys, names, message texts, or addresses by [`LoggingTests.cs`](tests/P2PMessenger.Integration.Tests/Connections/LoggingTests.cs) and [`LogFileTests.cs`](tests/P2PMessenger.Integration.Tests/AppSlice/LogFileTests.cs). |
| **Static analysis & build discipline** | Builds compile with `-warnaserror`, Roslyn `latest-recommended` analyzers, nullable reference types enabled, `dotnet format --verify-no-changes`, locked NuGet restores, and automated vulnerability scanning in CI. |

### 6.2. Documentation and Code Comment Policy

Consistent with [`README.md`](README.md), P2PMessenger intentionally omits hand-written inline comments in source code. Inline comments in security-critical codebases frequently drift out of sync with behavior during refactoring and can mislead reviewers. Instead, P2PMessenger expresses intent through small, single-purpose types and explicit method names, enforces invariants via compiler analyzers and 2,172 automated tests, and maintains all cryptographic rationale, wire byte layouts, domain-separation labels, database protection rules, and UI architecture in four versioned public documents: [`CRYPTOGRAPHY.md`](CRYPTOGRAPHY.md), [`API.md`](API.md), [`src/P2PMessenger.Storage/README.md`](src/P2PMessenger.Storage/README.md), and [`src/P2PMessenger.UI/README.md`](src/P2PMessenger.UI/README.md).

### 6.3. Critical Assessment of Real-World Limitations

A realistic cryptographic evaluation must acknowledge where the current design trades off theoretical maximum security against usability, offline reliability, or platform constraints:

| Limitation | Technical Cause | Practical Impact | Potential Future Mitigation |
| --- | --- | --- | --- |
| **Managed GC residency of passphrase and Keystore buffers** | .NET `string` values (user passphrases) are immutable and cannot be deterministically zeroed; Android Keystore JCA receives a managed Java `byte[]` copy. | Passphrase or wrapped-key bytes may remain in heap memory until garbage-collected and overwritten. | Move passphrase input to pinned `char[]`/`byte[]` buffers and zero immediately after `Argon2id`. |
| **Per-session rather than per-message forward secrecy** | `Noise_KK` provides fresh ephemeral keys per connection, and groups rotate keys per membership epoch, without a Double Ratchet or Sender Keys chain. | Compromising active RAM of a running device exposes the current session's transport keys and current group epoch key. | Add symmetric transport rekeying (`Noise` `Rekey()`) or a Double Ratchet / Sender Keys layer in a later release. |
| **Unchanged database `DataKey` on passphrase change** | Changing the passphrase re-wraps the existing 256-bit `DataKey` with a new salt and nonce rather than re-encrypting every row. | An attacker who obtained an earlier database copy and knew the old passphrase can still decrypt later copies if they also obtain the OS key-store share (or on Format 1 devices). | Offer an explicit re-key operation that generates a new `DataKey` and re-seals all database rows in one transaction. |
| **Plain structural SQLite columns and rollback** | Row counts, `contact.key_checked`, `contact.added_via`, and `message_delivery.state` are stored as plain integers, and SQLite has no monotonic hardware rollback counter. | An attacker with file-system access sees conversation counts and, with write access, could toggle plain flags or restore an older database snapshot undetected. | Authenticate plain state columns with a per-row MAC or encrypt the entire database container (e.g., SQLCipher) if structural secrecy is required. |
| **Classical-only asymmetric key agreement** | `X25519` and `Ed25519` are vulnerable to Shor's algorithm on a future cryptographically relevant quantum computer (harvest-now-decrypt-later risk on recorded traffic). | Long-term recorded `Noise_KK` network traffic could eventually be decrypted if quantum computers break Curve25519 (whereas `Noise_NKpsk0` already mixes a 256-bit PSK and all symmetric primitives retain ≥ 128-bit post-quantum security). | Upgrade peer handshakes to hybrid post-quantum Noise (`ML-KEM-768 + X25519` [17]) once standardized KEM support ships in `libsodium`/`NSec`. |
| **Residual LAN metadata, DPAPI flash retention, and single-admin groups** | LAN discovery broadcasts 274-byte UDP beacons with a cleartext port; Windows DPAPI keeps no per-database erasable wrapping key; single-authority groups rely on `AuthorityKey` for epoch rotation. | Local observers see app presence and listening port; on Windows flash drives, deleted DPAPI-protected blocks could be recovered forensically by the same Windows account; if a 3+ member group's sole admin permanently loses their device without handing over authority, remaining members can keep chatting on the current epoch but cannot rotate epochs. | Optional LAN-only toggle or encrypted port field; DPAPI-NG / TPM-bound erasable wrapping key on Windows; quorum-based admin recovery for groups. |

---

## 7. Testing, Attack Simulation, and Performance Evaluation

This section documents how P2PMessenger verifies cryptographic correctness against published test vectors, evaluates resilience through automated attack simulations and network traffic capture, measures Release-build performance and asymptotic complexity, and interprets the empirical results against theoretical expectations and industry benchmarks.

### 7.1. Verification Architecture, Known-Answer Vectors, and Coverage

P2PMessenger verifies its cryptographic layers through an automated xUnit v3 test suite comprising **2,172** tests across the desktop solution (**2,145** passing by default in Release mode, **0** failing, and **27** environment-gated tests covering live Tor integration, Linux Secret Service, and the 6 opt-in cryptographic performance benchmarks). Line coverage across the four backend projects reaches **92.0%** overall (**93.5%** in `P2PMessenger.Core`, **93.7%** in `P2PMessenger.Storage`, **92.6%** in `P2PMessenger.Application`, and **88.5%** in `P2PMessenger.Transport`), with every public cryptographic primitive and protocol format backed by deterministic known-answer tests (KATs):

| Primitive / Protocol | Standard / Vector Source | Verified Test File | What Is Checked |
| --- | --- | --- | --- |
| `Ed25519` signatures | RFC 8032 [2] Section 7.1 test vectors 1-3 | [`Ed25519Tests.cs`](tests/P2PMessenger.Core.Tests/Crypto/Ed25519Tests.cs) | Deterministic signing, verification, strict canonical encoding, wrong-key and single-bit signature rejection |
| `X25519` key agreement | RFC 7748 [1] Section 6.1 test vectors + low-order point list | [`X25519Tests.cs`](tests/P2PMessenger.Core.Tests/Crypto/X25519Tests.cs), [`X25519AgreementTests.cs`](tests/P2PMessenger.Core.Tests/Crypto/X25519AgreementTests.cs) | Exact shared-secret derivation, bit-255 and `u >= p` canonical checks, rejection of all small-order points (`0`, `1`, order-8 points) |
| `BLAKE2b`, `SHA3-256`, `SHA-512`, `HMAC` | RFC 7693 [5], FIPS 202 [12], FIPS 180-4 [13], RFC 2104 [7] | [`DigestsTests.cs`](tests/P2PMessenger.Core.Tests/Crypto/DigestsTests.cs) | Exact hash outputs on empty, short, and multi-block inputs; keyed MAC sensitivity |
| `Base32` & Tor v3 `.onion` | RFC 4648 [9], Tor `rend-spec-v3` [21] | [`Base32Tests.cs`](tests/P2PMessenger.Core.Tests/Text/Base32Tests.cs), [`OnionAddressTests.cs`](tests/P2PMessenger.Core.Tests/Identity/OnionAddressTests.cs) | Exact 56-character address derivation, `.onion checksum` SHA3-256 verification, version-byte and corrupted-checksum rejection |
| `Noise_KK` & `Noise_NKpsk0` | Noise Protocol Framework rev. 34 [16] + published repo vectors | [`SessionVectorTests.cs`](tests/P2PMessenger.Core.Tests/Sessions/SessionVectorTests.cs), [`SessionTests.cs`](tests/P2PMessenger.Core.Tests/Sessions/SessionTests.cs), [`CopySessionTests.cs`](tests/P2PMessenger.Core.Tests/Copy/CopySessionTests.cs) | Exact handshake message bytes, transcript hash `h`, split transport keys, directional nonce separation, and `0x00` PSK-confirmation frame |
| Per-record SQLite AEAD & `Argon2id` | `draft-irtf-cfrg-xchacha-03` [4], RFC 9106 [8], RFC 5869 [6] | [`RecordKeysTests.cs`](tests/P2PMessenger.Storage.Tests/Protection/RecordKeysTests.cs), [`PassphraseKeyWrapTests.cs`](tests/P2PMessenger.Storage.Tests/Protection/PassphraseKeyWrapTests.cs) | Exact `XChaCha20-Poly1305` sealed bytes, `table\|column\|row_id` AD binding, keyed lookup indices, Format 1 and Format 2 wrap/unwrap vectors |
| Group records, messages, acks, epochs | Encrypt-then-Sign & epoch rotation invariants | [`GroupRecordTests.cs`](tests/P2PMessenger.Core.Tests/Groups/GroupRecordTests.cs), [`GroupMessageTests.cs`](tests/P2PMessenger.Core.Tests/Groups/GroupMessageTests.cs), [`GroupSummaryTests.cs`](tests/P2PMessenger.Core.Tests/Groups/GroupSummaryTests.cs), [`GroupAcknowledgementTests.cs`](tests/P2PMessenger.Core.Tests/Groups/GroupAcknowledgementTests.cs), [`GroupMembershipTests.cs`](tests/P2PMessenger.Core.Tests/Groups/GroupMembershipTests.cs) | Deterministic group IDs, signature-before-decryption order, author-key binding, leave/remove proof verification, ascending epoch enforcement |

### 7.2. Attack Simulation and Resilience Evaluation

To validate the threat model in Section 5.2 beyond happy-path functional testing, P2PMessenger includes dedicated adversarial simulations covering chosen-plaintext, chosen-ciphertext, man-in-the-middle, replay, offline brute-force, side-channel, insider-forgery, and denial-of-service scenarios:

| Attack Class | Simulated Adversarial Scenario | Automated Test / Evidence | Observed Outcome |
| --- | --- | --- | --- |
| **Chosen-Plaintext (IND-CPA) & Length Side-Channel** | Encrypt identical 1-byte and 100-byte plaintexts repeatedly under the same `Noise_KK` session, the same group epoch key (64 seals), and the same SQLite `RecordKeys` row coordinates (64 seals). | [`AttackSimulationTests.cs` (Core)](tests/P2PMessenger.Core.Tests/Crypto/AttackSimulationTests.cs), [`AttackSimulationTests.cs` (Storage)](tests/P2PMessenger.Storage.Tests/Protection/AttackSimulationTests.cs) | 100% distinct nonces and ciphertexts; `Noise_KK` padded frames for 1-byte and 100-byte plaintexts produce identical 274-byte wire frames (`2 + 256 + 16`). |
| **Chosen-Ciphertext (INT-CTXT / CCA) & Cross-Row Swap** | Flip every single byte across `Noise_KK` handshake messages, transport ciphertexts, Poly1305 tags, and length headers; corrupt sealed SQLite blobs or move a valid sealed blob from one row/column to another. | [`SessionTamperTests.cs`](tests/P2PMessenger.Core.Tests/Sessions/SessionTamperTests.cs), [`TamperTests.cs`](tests/P2PMessenger.Storage.Tests/Repositories/TamperTests.cs) | Every single-byte tamper and cross-row swap is rejected before plaintext release; database startup fails closed when any sealed row is corrupted. |
| **Man-in-the-Middle, Unknown-Key-Share & Cross-Domain Replay** | Impersonate a peer with a wrong static key or wrong PSK; replay a valid `ContactCode` `Ed25519` signature across raw body and `group-message`, `group-record`, and `group-ack` domain prefixes; attempt connection from an unlisted stranger. | [`AttackSimulationTests.cs` (Core)](tests/P2PMessenger.Core.Tests/Crypto/AttackSimulationTests.cs), [`CopySessionTests.cs`](tests/P2PMessenger.Core.Tests/Copy/CopySessionTests.cs), [`StrangerTests.cs`](tests/P2PMessenger.E2E.Tests/Scenarios/StrangerTests.cs) | All wrong-key/wrong-PSK handshakes fail; cross-domain signature replays return `false`; strangers are dropped before handshake state is accepted. |
| **Replay, Reordering & Truncation** | Replay previously accepted `Noise_KK` frames, reorder frames in-flight, truncate ciphertext frames, and replay LAN UDP discovery beacons with seen nonces. | [`SessionTamperTests.cs`](tests/P2PMessenger.Core.Tests/Sessions/SessionTamperTests.cs), [`RecentNoncesTests.cs`](tests/P2PMessenger.Transport.Tests/Discovery/RecentNoncesTests.cs) | Out-of-order and replayed transport frames fail AEAD nonce authentication and tear down the session; replayed UDP nonces are dropped. |
| **Offline Passphrase Brute-Force (Format 1 vs. Format 2)** | Attempt wrong passphrases against a Format 1 `Argon2id` wrap at `PassphraseKdf.Default` (`64 MiB / 3 passes`); attempt to unwrap a Format 2 hybrid wrap using the **exact correct passphrase** but a wrong or missing OS key-store share. | [`AttackSimulationTests.cs` (Storage)](tests/P2PMessenger.Storage.Tests/Protection/AttackSimulationTests.cs), [`LockTests.cs`](tests/P2PMessenger.E2E.Tests/Scenarios/LockTests.cs) | All wrong Format 1 guesses fail with `WrongPassphrase` (~75 ms per guess); Format 2 rejects even the exact correct passphrase without the hardware/OS keystore share. |
| **Caller-Hint Brute-Force & Constant-Time Comparison** | Probe `ConnectionHint.TryIdentify` with 1,000 random forged `(nonce, tag)` pairs against a contact list; verify constant-time `CryptographicOperations.FixedTimeEquals` on tags, MACs, and checksums. | [`AttackSimulationTests.cs` (Core)](tests/P2PMessenger.Core.Tests/Crypto/AttackSimulationTests.cs), [`ConnectionHintTests.cs`](tests/P2PMessenger.Core.Tests/Sessions/ConnectionHintTests.cs) | 0 false positives across 1,000 forged hints; no unauthenticated caller identity is leaked. |
| **Dishonest Group Member / Insider Forgery** | Forge a group message or group acknowledgement under another member's identity key, relay tampered acknowledgements, or send messages from a removed/departed member on a new epoch. | [`GroupMessageTests.cs`](tests/P2PMessenger.Core.Tests/Groups/GroupMessageTests.cs), [`GroupAcknowledgementTests.cs`](tests/P2PMessenger.Core.Tests/Groups/GroupAcknowledgementTests.cs), [`GroupTests.cs`](tests/P2PMessenger.E2E.Tests/Scenarios/GroupTests.cs) | Forged signatures fail verification before decryption or state mutation; removed members cannot decrypt or forge messages under the rotated epoch key. |
| **Connection & UDP Flooding (DoS)** | Exceed concurrent-connection caps, per-IP handshake rates, and malformed UDP beacon bursts. | [`AdmissionControlTests.cs`](tests/P2PMessenger.Transport.Tests/Admission/AdmissionControlTests.cs), [`LocalNetworkDiscoveryTests.cs`](tests/P2PMessenger.Transport.Tests/Discovery/LocalNetworkDiscoveryTests.cs) | Excess connections and malformed packets are shed cleanly before expensive `X25519` work. |
| **Passive Wire Sniffing & Stolen Database Inspection** | Inspect a live LAN packet capture (`623,576` bytes across TCP and UDP via `tshark`) and inspect on-disk SQLite files from an encrypted profile. | [`MessengerDatabaseTests.cs`](tests/P2PMessenger.Storage.Tests/Repositories/MessengerDatabaseTests.cs), [`PcCopyTests.cs`](tests/P2PMessenger.E2E.Tests/Scenarios/PcCopyTests.cs) | `0` plaintext message strings, display names, or private keys appear in the packet capture or on disk; all `108` captured LAN discovery datagrams are uniform 274-byte frames. |

### 7.3. Cryptographic Performance and Computational Complexity Analysis

All performance benchmarks were executed on a Release build (`-c Release`) with JIT warm-up prior to timing, using `Stopwatch.GetTimestamp()` for high-resolution sampling.

**Test Environment:**
- **CPU:** AMD Ryzen 5 5600H (6 physical cores / 12 threads, x64)
- **Operating System:** Operating System: Windows 11 (26H2, build 26300, x64)
- **Runtime & Crypto Stack:** `.NET 10.0.404`, `NSec.Cryptography 26.4.0` (`libsodium 1.0.22`)
- **Reproduction (PowerShell, cross-platform Release build):**

```powershell
dotnet build P2PMessenger.Desktop.slnf -c Release --no-restore
$env:P2PM_CRYPTO_BENCH='1'
dotnet exec tests/P2PMessenger.Core.Tests/bin/Release/net10.0/P2PMessenger.Core.Tests.dll --filter-class '*CryptoBenchmarkTests' --show-live-output on
dotnet exec tests/P2PMessenger.Storage.Tests/bin/Release/net10.0/P2PMessenger.Storage.Tests.dll --filter-class '*StorageCryptoBenchmarkTests' --show-live-output on
```

#### 7.3.1. Asymmetric Primitives, Hash Functions, Identity Derivation, and Handshakes

| Operation | Median | p95 | Throughput / Rate | Complexity |
| --- | --- | --- | --- | --- |
| `Ed25519` Key Generation | `43.50 µs` | `63.40 µs` | `22,989 ops/s` | `O(1)` |
| `Ed25519` Sign (`64 B`) | `33.80 µs` | `34.40 µs` | `29,586 ops/s` | `O(L)` |
| `Ed25519` Sign (`1,024 B`) | `37.90 µs` | `38.50 µs` | `26,385 ops/s` | `O(L)` |
| `Ed25519` Verify (`64 B`) | `92.60 µs` | `106.50 µs` | `10,799 ops/s` | `O(L)` |
| `Ed25519` Verify (`1,024 B`) | `94.40 µs` | `99.20 µs` | `10,593 ops/s` | `O(L)` |
| `X25519` Key Generation | `42.30 µs` | `45.90 µs` | `23,641 ops/s` | `O(1)` |
| `X25519` Diffie-Hellman Agreement | `92.70 µs` | `114.00 µs` | `10,787 ops/s` | `O(1)` |
| `BLAKE2b-256` (`64 B` / `1,024 B` / `16,384 B`) | `0.20` / `0.90` / `13.00 µs` | `0.30` / `1.00` / `13.20 µs` | `320.0` / `1,137.8` / `1,260.3 MB/s` | `O(L)` |
| `SHA3-256` (`64 B` / `1,024 B` / `16,384 B`) | `0.50` / `3.20` / `46.20 µs` | `0.60` / `3.30` / `49.80 µs` | `128.0` / `320.0` / `354.6 MB/s` | `O(L)` |
| `Fingerprint.Of` (30-digit identity code) | `0.40 µs` | `0.50 µs` | `2,500,000 ops/s` | `O(1)` |
| `OnionAddress.FromPublicKey` (Tor v3) | `1.20 µs` | `1.60 µs` | `833,333 ops/s` | `O(1)` |
| `Noise_KK` Full Handshake + Confirm (both sides, 4 DH/peer = 8 DH total) | `1.038 ms` | `1.304 ms` | `964 handshakes/s` | `O(1)` |
| `Noise_NKpsk0` Full Handshake + Confirm (both sides, 2 DH/peer = 4 DH total) | `0.689 ms` | `0.776 ms` | `1,452 handshakes/s` | `O(1)` |

#### 7.3.2. Symmetric AEAD, Group Encrypt-then-Sign, and Storage Encryption

| Operation | Payload Size | Median | p95 | Throughput |
| --- | --- | --- | --- | --- |
| `Noise_KK` Encrypt + Decrypt (padded frame) | `64 B` | `2.30 µs` | `2.90 µs` | `27.8 MB/s` |
| `Noise_KK` Encrypt + Decrypt (padded frame) | `512 B` | `4.20 µs` | `4.80 µs` | `121.9 MB/s` |
| `Noise_KK` Encrypt + Decrypt (padded frame) | `2,048 B` | `11.60 µs` | `12.70 µs` | `176.6 MB/s` |
| `Noise_KK` Encrypt + Decrypt (padded frame) | `16,000 B` | `42.10 µs` | `48.20 µs` | `380.0 MB/s` |
| `GroupMessage.Seal` (`XChaCha20-Poly1305` + `Ed25519` Sign) | `64 B` / `1,024 B` / `16,000 B` | `36.20` / `41.40` / `124.00 µs` | `37.50` / `45.20` / `130.60 µs` | `1.8` / `24.7` / `129.0 MB/s` |
| `GroupMessage.Verify+Open` (`Ed25519` Verify + `XChaCha20-Poly1305`) | `64 B` / `1,024 B` / `16,000 B` | `94.80` / `97.60` / `152.30 µs` | `100.00` / `103.90` / `205.10 µs` | `0.7` / `10.5` / `105.1 MB/s` |
| `RecordKeys.Seal` (`XChaCha20-Poly1305`, SQLite) | `64 B` / `1,024 B` / `16,384 B` | `1.00` / `1.80` / `18.20 µs` | `1.50` / `2.50` / `18.90 µs` | `64.0` / `568.9` / `900.2 MB/s` |
| `RecordKeys.TryOpen` (`XChaCha20-Poly1305`, SQLite) | `64 B` / `1,024 B` / `16,384 B` | `1.00` / `1.80` / `17.90 µs` | `1.00` / `2.40` / `19.10 µs` | `64.0` / `568.9` / `915.3 MB/s` |
| `RecordKeys.Lookup` (keyed `BLAKE2b-256` index) | `32 B` | `0.40 µs` | `0.50 µs` | `2,500,000 ops/s` |

#### 7.3.3. `Argon2id` Parameter Sweep and Offline Brute-Force Resistance

| Profile (`Memory / Passes / Lanes`) | Median | Mean | Single-Core Rate | Expected Format 1 Crack Time (50% Keyspace, 1 Core / 1,000 guesses/s Rig) |
| --- | --- | --- | --- | --- |
| `16 MiB / 2 passes / p=1` | `11.87 ms` | `11.74 ms` | `84.21 guesses/s` | - (below RFC 9106 [8] 64 MiB recommendation) |
| `64 MiB / 2 passes / p=1` (`libsodium` interactive) | `52.78 ms` | `52.74 ms` | `18.95 guesses/s` | - |
| **`64 MiB / 3 passes / p=1` (P2PMessenger default)** | **`75.54 ms`** | **`76.51 ms`** | **`13.24 guesses/s`** | **40-bit: 1,316 yr / 17.4 yr; 60-bit: 1.38 × 10^9 yr / 1.83 × 10^7 yr; 80-bit: 1.45 × 10^15 yr / 1.92 × 10^13 yr** |
| `128 MiB / 3 passes / p=1` | `154.56 ms` | `155.40 ms` | `6.47 guesses/s` | - |
| `256 MiB / 3 passes / p=1` (`libsodium` moderate) | `326.62 ms` | `329.98 ms` | `3.06 guesses/s` | - |
| **Format 2 Hybrid Wrap (`64 MiB / 3 passes` + Keystore share)** | **`74.52 ms`** | **`74.84 ms`** | - | **Offline attack without hardware keystore share requires 256-bit key recovery (`2^256`) regardless of passphrase entropy** |

For a weak 6-digit PIN (`10^6` possibilities), Format 1 alone would take ~10.5 hours on a single core (or ~8.3 minutes at 1,000 guesses/s), which demonstrates why Format 2's hardware-backed OS key-store share is used whenever available and why users on Format 1 should choose high-entropy passphrases (at least 60 bits, e.g., a 5-word Diceware passphrase).

#### 7.3.4. Asymptotic Complexity Verification (`O(N)` Contact Scanning and `O(M)` Startup Validation)

| Operation | Scale (`N` Contacts or `M` Messages) | Median | p95 | Per-Item Cost | Empirical Scaling |
| --- | --- | --- | --- | --- | --- |
| `ConnectionHint.TryIdentify` (unknown caller) | `N = 10` / `50` / `100` / `500` | `4.70` / `22.90` / `45.30` / `225.20 µs` | `4.80` / `23.20` / `46.30` / `244.90 µs` | `0.470` / `0.458` / `0.453` / `0.450 µs/contact` | Linear `O(N)` (`0.23 ms` at 500 contacts) |
| `Announcement.TryRecognize` (unknown UDP beacon) | `N = 10` / `50` / `100` / `500` | `18.70` / `92.30` / `185.40` / `940.70 µs` | `18.80` / `95.60` / `189.90` / `1,276.80 µs` | `1.870` / `1.846` / `1.854` / `1.881 µs/contact` | Linear `O(N)` (`0.94 ms` at 500 contacts) |
| `DatabaseStartup.LoadEverything` (fail-closed SQLite decryption) | `M = 100` / `500` / `2,000` | `1.62` / `5.06` / `17.05 ms` | - | `16.17` / `10.12` / `8.53 µs/message` | Linear `O(M)` (~0.8 ms fixed overhead + ~8.1 µs/row) |

### 7.4. Interpretation Against Theoretical Expectations and Industry Benchmarks

1. **Alignment with eBACS / SUPERCOP and `libsodium` x86-64 baselines [31]:** On modern x86-64 processors (Zen 3 / Ryzen 5000 series), `libsodium` / SUPERCOP reference timings place `Ed25519` signing at ~30-45 µs, `Ed25519` verification at ~85-110 µs, variable-base `X25519` scalar multiplication at ~45-55 µs, `BLAKE2b-256` above 1.0 GB/s on 16 KiB buffers, and `XChaCha20-Poly1305` at 800-1,000 MB/s. P2PMessenger's measured Release numbers (`Ed25519` Sign `33.80 µs`, Verify `92.60 µs`, `BLAKE2b-256` `1,260.3 MB/s`, `RecordKeys` `900-915 MB/s`) fall directly within expected native `libsodium` bounds. In `X25519Agreement.TryAgree`, `NSec` allocates and disposes a `SharedSecret` backed by guarded `libsodium` memory (`sodium_malloc`), adding ~40-50 µs of OS guard-page protection overhead on top of raw scalar multiplication (`92.70 µs` total). This matches the full handshake measurements arithmetically: `8 × 92.7 µs + 2 × 42.3 µs ≈ 0.83 ms` of `X25519` work out of `1.038 ms` for `Noise_KK`, and `4 × 92.7 µs + 2 × 42.3 µs ≈ 0.46 ms` out of `0.689 ms` for `Noise_NKpsk0`, with the remainder spent in `BLAKE2b` transcript hashing, `HKDF`, and `ChaCha20-Poly1305` framing.
2. **Empirical confirmation of algorithm trade-offs (Section 2):** At 16 KiB, `BLAKE2b-256` (`1,260.3 MB/s`) outperforms `SHA3-256` (`354.6 MB/s`) by **3.55×** in software, confirming why `BLAKE2b` is used for Noise transcripts, caller hints, LAN announcements, and SQLite lookups while `SHA3-256` is reserved strictly for Tor v3 `.onion` address checksums mandated by `rend-spec-v3` [21]. Similarly, `GroupMessage` timings show that small-message latency is dominated by the fixed `Ed25519` signature (`~34 µs` sign, `~93 µs` verify), while the symmetric `XChaCha20-Poly1305` cost scales linearly to `105-129 MB/s` at 16 KiB.
3. **Compliance with RFC 9106 [8] and OWASP Password Storage guidelines [32]:** OWASP recommends `Argon2id` with at least `46 MiB / 1 pass` (or `19 MiB / 2 passes`), and RFC 9106 recommends `64 MiB / 3 passes` for constrained environments. P2PMessenger's default (`64 MiB / 3 passes / p=1`) meets RFC 9106's second recommended configuration, adds **43% more work** than `libsodium`'s `interactive` preset (`75.54 ms` vs. `52.78 ms`), and remains well below a 100 ms interactive unlock threshold on desktop while staying feasible on mid-range Android devices.
4. **End-to-end transport overhead:** A full `Noise_KK` handshake (`1.038 ms`) and encrypted message round-trip (`2.30-4.20 µs` for typical chat messages) represent **< 0.2%** of Tor's ~0.7 s median end-to-end delivery latency and a negligible fraction of LAN TCP round-trip time (~1-5 ms). Even for a 500-contact address book (far above P2PMessenger's friend-to-friend target), `ConnectionHint` (`0.23 ms`) and `Announcement` (`0.94 ms`) scanning confirm flat `O(N)` scaling well under 1 ms, and full fail-closed decryption of 2,000 stored messages completes in `17.05 ms` (`~8.5 µs/message`).

---

## 8. Criterion Compliance and Verification Matrix

The table below maps every requirement of the diploma project Cryptography criterion ("Claimed in Criterion") to its exact location in this repository ("Where Implemented") and reproducible verification procedure ("How to Verify").

| Claimed in Criterion | Where Implemented | How to Verify |
| --- | --- | --- |
| **Theoretical foundation (20%): Review of cryptographic concepts** (symmetric/asymmetric encryption, hashing, signatures, KDFs, AKE, key management) | [Section 1](#1-overview-of-cryptographic-concepts-in-p2pmessenger); summary table linking all 13 primitive roles in [`src/P2PMessenger.Core`](src/P2PMessenger.Core) and [`src/P2PMessenger.Storage`](src/P2PMessenger.Storage) | Inspect [Section 1](#1-overview-of-cryptographic-concepts-in-p2pmessenger) and verify each linked class exists and delegates to `NSec.Cryptography` 26.4.0 (`libsodium` 1.0.22) or Android Keystore |
| **Theoretical foundation (20%): Discussion & selection of algorithms and frameworks** (`AES`, `ChaCha20`/`XChaCha20`, `RSA`, `ECC`, `SHA-3`, `BLAKE2b`, `Argon2id`, `TLS`, `Signal`, `MLS`, `Noise`, `HE`, `ML-KEM`) | [Section 2](#2-comparative-analysis-of-cryptographic-algorithms-and-frameworks) (Subsections 2.1-2.6 with comparative tables and out-of-scope analysis for homomorphic encryption and post-quantum `ML-KEM` [17]) | Review [Section 2](#2-comparative-analysis-of-cryptographic-algorithms-and-frameworks) and confirm `Directory.Packages.props` pins `NSec.Cryptography` 26.4.0 with no legacy `MD5`/`SHA-1`/`RSA` dependencies |
| **Theoretical foundation (20%): Mathematical principles underlying chosen primitives** | [Section 3](#3-mathematical-principles-underlying-the-chosen-primitives) (`X25519` Curve25519 Montgomery ladder, `Ed25519` twisted Edwards & 7 ASCII domain labels, `ChaCha20`/`XChaCha20`/`AES-GCM`, `BLAKE2b`/`SHA3-256`/`HKDF`, `Argon2id`, `Noise_KK` & `Noise_NKpsk0` state machines, Group Encrypt-then-Sign) | Cross-check formulas in [Section 3](#3-mathematical-principles-underlying-the-chosen-primitives) against [`X25519PublicKey.cs`](src/P2PMessenger.Core/Crypto/X25519PublicKey.cs), [`Ed25519KeyPair.cs`](src/P2PMessenger.Core/Crypto/Ed25519KeyPair.cs), [`KkHandshake.cs`](src/P2PMessenger.Core/Noise/KkHandshake.cs), [`NkPsk0Handshake.cs`](src/P2PMessenger.Core/Noise/NkPsk0Handshake.cs), and [`GroupMessage.cs`](src/P2PMessenger.Core/Groups/GroupMessage.cs) |
| **Design & justification (25%): System architecture diagram showing where cryptography is applied** | [Section 4.1](#41-layered-cryptographic-system-architecture) (Mermaid architecture diagram across UI, Application, Core, Transport, Storage, OS Key Stores, and `libsodium`) | Render [Section 4.1](#41-layered-cryptographic-system-architecture) and verify layer boundaries via architecture tests in `tests/P2PMessenger.Core.Tests` and `tests/P2PMessenger.Integration.Tests` |
| **Design & justification (25%): Key management strategy, hierarchy, and lifecycle** | [Section 4.2](#42-key-hierarchy-separation-and-lifecycle) (Mermaid key hierarchy + lifecycle table); [`KeySet.cs`](src/P2PMessenger.Core/Identity/KeySet.cs), [`PairwiseKeys.cs`](src/P2PMessenger.Core/Sessions/PairwiseKeys.cs), [`GroupKey.cs`](src/P2PMessenger.Core/Groups/GroupKey.cs), [`PassphraseKeyWrap.cs`](src/P2PMessenger.Storage/Protection/PassphraseKeyWrap.cs) | Run `dotnet test --project tests/P2PMessenger.Core.Tests -c Release` and `dotnet test --project tests/P2PMessenger.Storage.Tests -c Release` to verify key separation, epoch rotation, and Format 1/2 wrapping |
| **Design & justification (25%): Security assumptions, trust boundaries, and supply-chain dependencies** | [Section 4.3](#43-security-assumptions-and-trust-boundaries) and [Section 4.4](#44-cryptographic-dependencies-and-supply-chain-verification); [`Directory.Packages.props`](Directory.Packages.props), [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt), [`tools/get-tor.ps1`](tools/get-tor.ps1) | Inspect [`Directory.Packages.props`](Directory.Packages.props) and lock files (`packages.lock.json`); run `dotnet build P2PMessenger.Desktop.slnf -c Release --no-restore -warnaserror` |
| **Design & justification (25%): Security requirements, threat model, resource trade-offs, and standards compliance** (NIST, ISO/IEC, IETF, Noise, Tor, OWASP MASVS) | [Section 5](#5-justification-of-cryptographic-choices) (5.1 Confidentiality/Integrity/Authentication/Deniability vs. Group Non-Repudiation; 5.2 6-adversary / 13-threat model; 5.3 CPU/RAM/QR/energy analysis; 5.4 NIST/ISO-IEC/IETF/MASVS matrix) | Review [Section 5](#5-justification-of-cryptographic-choices) and trace each mitigated threat to its automated test in [Section 7.2](#72-attack-simulation-and-resilience-evaluation) |
| **Implementation quality (25%): Working software prototype integrating all cryptographic components** | 96 cryptographic and key-store `.cs` files across [`src/P2PMessenger.Core`](src/P2PMessenger.Core), [`src/P2PMessenger.Storage`](src/P2PMessenger.Storage), [`src/P2PMessenger.Transport`](src/P2PMessenger.Transport), [`src/P2PMessenger.Desktop`](src/P2PMessenger.Desktop), and [`src/P2PMessenger.Android`](src/P2PMessenger.Android) (see [Section 6.1](#61-code-quality-and-cryptographic-hygiene)) | Run `dotnet build P2PMessenger.Desktop.slnf -c Release -warnaserror` (0 warnings, 0 errors) and `dotnet format P2PMessenger.Desktop.slnf --no-restore --verify-no-changes` (exit 0) |
| **Implementation quality (25%): Platform OS key wrapping and passphrase protection** | [`DpapiKeyProtector.cs`](src/P2PMessenger.Desktop/KeyStores/DpapiKeyProtector.cs), [`SecretServiceKeyProtector.cs`](src/P2PMessenger.Desktop/KeyStores/SecretServiceKeyProtector.cs), [`AndroidKeystoreKeys.cs`](src/P2PMessenger.Android/KeyStores/AndroidKeystoreKeys.cs), [`AndroidKeystoreKeyProtector.cs`](src/P2PMessenger.Android/KeyStores/AndroidKeystoreKeyProtector.cs), [`PassphraseKeyWrap.cs`](src/P2PMessenger.Storage/Protection/PassphraseKeyWrap.cs) | Run `dotnet test --project tests/P2PMessenger.Storage.Tests -c Release --filter-class '*PassphraseKeyWrapTests'` and `dotnet test --project tests/P2PMessenger.Desktop.Tests -c Release` |
| **Implementation quality (25%): No keys, passwords, or tokens stored in repository** | Verified across all tracked files in `git ls-files` (all test keys are generated at runtime via OS CSPRNG or public RFC test vectors) | Run secret-pattern check on `git ls-files` (0 private-key files, 0 API tokens, 0 hardcoded passwords) |
| **Implementation quality (25%): Critical assessment of real-world limitations** | [Section 6.3](#63-critical-assessment-of-real-world-limitations) (6 documented limitations: GC residency, per-session vs. per-message forward secrecy, unchanged `DataKey`, plain structural SQLite columns/rollback, post-quantum harvest-now-decrypt-later, LAN port / DPAPI flash / single-admin group) | Review [Section 6.3](#63-critical-assessment-of-real-world-limitations) for technical causes, practical impact, and concrete future mitigations |
| **Testing & evaluation (20%): Functional correctness, KAT vectors, and code coverage** | [Section 7.1](#71-verification-architecture-known-answer-vectors-and-coverage); [`Ed25519Tests.cs`](tests/P2PMessenger.Core.Tests/Crypto/Ed25519Tests.cs), [`X25519Tests.cs`](tests/P2PMessenger.Core.Tests/Crypto/X25519Tests.cs), [`DigestsTests.cs`](tests/P2PMessenger.Core.Tests/Crypto/DigestsTests.cs), [`OnionAddressTests.cs`](tests/P2PMessenger.Core.Tests/Identity/OnionAddressTests.cs), [`SessionVectorTests.cs`](tests/P2PMessenger.Core.Tests/Sessions/SessionVectorTests.cs), [`RecordKeysTests.cs`](tests/P2PMessenger.Storage.Tests/Protection/RecordKeysTests.cs), [`PassphraseKeyWrapTests.cs`](tests/P2PMessenger.Storage.Tests/Protection/PassphraseKeyWrapTests.cs) | Run `dotnet test --solution P2PMessenger.Desktop.slnf -c Release --no-build` (**2,172** total: **2,145** passed, **0** failed, **27** environment-gated; **92.0%** backend line coverage) |
| **Testing & evaluation (20%): Attack simulation and resilience evaluation** (IND-CPA, INT-CTXT/CCA, MITM, replay, brute-force, side-channel, insider forgery, DoS, wire capture) | [Section 7.2](#72-attack-simulation-and-resilience-evaluation); [`AttackSimulationTests.cs` (Core)](tests/P2PMessenger.Core.Tests/Crypto/AttackSimulationTests.cs), [`AttackSimulationTests.cs` (Storage)](tests/P2PMessenger.Storage.Tests/Protection/AttackSimulationTests.cs), [`SessionTamperTests.cs`](tests/P2PMessenger.Core.Tests/Sessions/SessionTamperTests.cs), [`TamperTests.cs`](tests/P2PMessenger.Storage.Tests/Repositories/TamperTests.cs), [`AdmissionControlTests.cs`](tests/P2PMessenger.Transport.Tests/Admission/AdmissionControlTests.cs), [`StrangerTests.cs`](tests/P2PMessenger.E2E.Tests/Scenarios/StrangerTests.cs) | Run `dotnet test --project tests/P2PMessenger.Core.Tests -c Release --filter-class '*AttackSimulationTests'` and `dotnet test --project tests/P2PMessenger.Storage.Tests -c Release --filter-class '*AttackSimulationTests'` (all 7 adversarial tests pass) |
| **Testing & evaluation (20%): Performance analysis (latency, throughput, computational complexity)** | [Section 7.3](#73-cryptographic-performance-and-computational-complexity-analysis); [`CryptoBenchmarkTests.cs`](tests/P2PMessenger.Core.Tests/Crypto/CryptoBenchmarkTests.cs), [`StorageCryptoBenchmarkTests.cs`](tests/P2PMessenger.Storage.Tests/Protection/StorageCryptoBenchmarkTests.cs) | Set `P2PM_CRYPTO_BENCH=1` and run the two Release `dotnet exec ... --show-live-output on` commands listed in [Section 7.3](#73-cryptographic-performance-and-computational-complexity-analysis) |
| **Testing & evaluation (20%): Interpretation against theoretical expectations and industry benchmarks** | [Section 7.4](#74-interpretation-against-theoretical-expectations-and-industry-benchmarks) (eBACS/SUPERCOP [31], `libsodium` x86-64 baselines, `NSec` `sodium_malloc` overhead & handshake arithmetic match, RFC 9106 [8], OWASP [32], < 0.2% Tor overhead) | Compare empirical numbers in [Section 7.3](#73-cryptographic-performance-and-computational-complexity-analysis) against the baselines and citations in [Section 7.4](#74-interpretation-against-theoretical-expectations-and-industry-benchmarks) |
| **Documentation & presentation (10%): Source code documentation, academic report, and references** | [`CRYPTOGRAPHY.md`](CRYPTOGRAPHY.md) (32 IEEE references in [Section 9](#9-references)), [`API.md`](API.md), [`README.md`](README.md), [`src/P2PMessenger.Storage/README.md`](src/P2PMessenger.Storage/README.md), and the standalone academic DOCX report submitted alongside this repository | Inspect [`CRYPTOGRAPHY.md`](CRYPTOGRAPHY.md), [`API.md`](API.md), and the submitted `Cryptography_Besau_Mikita.docx` report (8 required sections + Appendix 1 compliance matrix) |

---

## 9. References

1. A. Langley, M. Hamburg, and S. Turner, *"Elliptic Curves for Security,"* IETF RFC 7748, Jan. 2016.
2. S. Josefsson and I. Liusvaara, *"Edwards-Curve Digital Signature Algorithm (EdDSA),"* IETF RFC 8032, Jan. 2017.
3. Y. Nir and A. Langley, *"ChaCha20 and Poly1305 for IETF Protocols,"* IETF RFC 8439, June 2018.
4. S. Arciszewski, *"XChaCha: eXtended-nonce ChaCha and AEAD\_XChaCha20\_Poly1305,"* Internet-Draft `draft-irtf-cfrg-xchacha-03`, Jan. 2020.
5. M.-J. Saarinen and J.-P. Aumasson, *"The BLAKE2 Cryptographic Hash and Message Authentication Code (MAC),"* IETF RFC 7693, Nov. 2015.
6. H. Krawczyk and P. Eronen, *"HMAC-based Extract-and-Expand Key Derivation Function (HKDF),"* IETF RFC 5869, May 2010.
7. H. Krawczyk, M. Bellare, and R. Canetti, *"HMAC: Keyed-Hashing for Message Authentication,"* IETF RFC 2104, Feb. 1997.
8. A. Biryukov, D. Dinu, D. Khovratovich, and S. Josefsson, *"Argon2 Memory-Hard Function for Password Hashing and Proof-of-Work Applications,"* IETF RFC 9106, Sept. 2021.
9. S. Josefsson, *"The Base16, Base32, and Base64 Data Encodings,"* IETF RFC 4648, Oct. 2006.
10. National Institute of Standards and Technology (NIST), *"Advanced Encryption Standard (AES),"* Federal Information Processing Standards Publication (FIPS) 197-upd1, May 2023.
11. M. Dworkin, *"Recommendation for Block Cipher Modes of Operation: Galois/Counter Mode (GCM) and GMAC,"* NIST Special Publication 800-38D, Nov. 2007.
12. National Institute of Standards and Technology (NIST), *"SHA-3 Standard: Permutation-Based Hash and Extendable-Output Functions,"* FIPS PUB 202, Aug. 2015.
13. National Institute of Standards and Technology (NIST), *"Secure Hash Standard (SHS),"* FIPS PUB 180-4, Aug. 2015.
14. E. Barker, *"Recommendation for Key Management, Part 1: General,"* NIST Special Publication 800-57 Part 1, Rev. 5, May 2020.
15. L. Chen, D. Moody, K. Randall, A. Regenscheid, and A. Robinson, *"Recommendations for Discrete Logarithm-based Cryptography: Elliptic Curve Domain Parameters,"* NIST Special Publication 800-186, Feb. 2023.
16. T. Perrin, *"The Noise Protocol Framework,"* Revision 34, July 2018.
17. National Institute of Standards and Technology (NIST), *"Module-Lattice-Based Key-Encapsulation Mechanism Standard (ML-KEM),"* FIPS PUB 203, Aug. 2024.
18. D. J. Bernstein, *"Curve25519: New Diffie-Hellman Speed Records,"* in *Proc. 9th Int. Conf. Theory and Practice of Public-Key Cryptography (PKC 2006)*, LNCS, vol. 3958, Springer, 2006, pp. 207-228.
19. D. J. Bernstein, N. Duif, T. Lange, P. Schwabe, and B.-Y. Yang, *"High-Speed High-Security Signatures,"* *Journal of Cryptographic Engineering*, vol. 2, no. 2, pp. 77-89, Sept. 2012.
20. A. Biryukov, D. Dinu, and D. Khovratovich, *"Argon2: New Generation of Memory-Hard Functions for Password Hashing and Other Applications,"* in *Proc. IEEE European Symposium on Security and Privacy (EuroS&P)*, 2016, pp. 292-302.
21. The Tor Project, *"Tor Rendezvous Specification - Version 3 (`rend-spec-v3`),"* Tor Specifications, 2024.
22. E. Rescorla, *"The Transport Layer Security (TLS) Protocol Version 1.3,"* IETF RFC 8446, Aug. 2018.
23. R. Barnes, B. Beurdouche, R. Robert, J. Millican, E. Omara, and K. Cohn-Gordon, *"The Messaging Layer Security (MLS) Protocol,"* IETF RFC 9420, July 2023.
24. M. Marlinspike and T. Perrin, *"The X3DH Key Agreement Protocol"* and *"The Double Ratchet Algorithm,"* Signal Protocol Specifications, Nov. 2016.
25. OWASP Foundation, *"Mobile Application Security Verification Standard (MASVS),"* Version 2.1.0, 2024.
26. P. A. Grassi, J. L. Fenton, E. M. Newton, R. A. Perlner, A. R. Regenscheid, W. E. Burr, J. P. Richer, N. B. Lefkovitz, J. M. Danker, Y.-Y. Choong, K. K. Greene, and M. F. Theofanos, *"Digital Identity Guidelines: Authentication and Lifecycle Management,"* NIST Special Publication 800-63B, June 2017.
27. International Organization for Standardization, *"Information security - Authenticated encryption,"* ISO/IEC 19772:2020, 2nd ed., 2020.
28. International Organization for Standardization, *"IT Security techniques - Digital signatures with appendix - Part 3: Discrete logarithm based mechanisms,"* ISO/IEC 14888-3:2018, 2018.
29. International Organization for Standardization, *"IT Security techniques - Hash-functions - Part 3: Dedicated hash-functions,"* ISO/IEC 10118-3:2018, 2018.
30. International Organization for Standardization, *"Information security - Key management - Part 3: Mechanisms using asymmetric techniques,"* ISO/IEC 11770-3:2021, 2021.
31. D. J. Bernstein and T. Lange, *"eBACS: ECRYPT Benchmarking of Cryptographic Systems (SUPERCOP),"* [Online]. Available: https://bench.cr.yp.to/
32. OWASP Foundation, *"Password Storage Cheat Sheet,"* OWASP Cheat Sheet Series, 2024.
