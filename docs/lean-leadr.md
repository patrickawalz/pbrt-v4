# LEAN and LEADR mapping

A normal map or a height map that is finer than the pixel cannot be averaged to a mean normal: the average of the normals of a
rough patch is a smooth surface, and a distant rough metal turns into a mirror. LEAN and LEADR keep the second moments of the
slopes with the mean, and both filter linearly, so the pyramid of the map (a mip map) holds them for every footprint.

Both are in `lean.cs` (the pyramid, `LeanMap`) and `leadr.cs` (`LeadrBxDF`, `LeadrConductorMaterial`).

## The pyramid

Per texel five numbers are kept: the slope b = (bx, by), and the moments M = (bx^2, bx by, by^2). A level is the mean of 2 x 2
texels of the level below (the last row and column repeat for an odd size). A lookup is the trilinear one: the level is
log2 of the largest footprint in texels (from dudx, dudy, dvdx, dvdy), the two levels are read bilinearly (the map repeats)
and mixed. The covariance of the slopes in the footprint is

    Sigma = M - b b^T

(its diagonal is clamped at zero against the rounding of the filter).

## LEAN: `"bool lean" true` with a `"string normalmap"`

The map is a tangent space normal map as for any material; the slope of a texel is (nx / nz, ny / nz).

* The shading normal is the normal of the filtered mean slope, not the bilinear lookup of the normals (which aliases).
* The roughness is widened by the spread that the mean hides: for the Trowbridge-Reitz and Beckmann distributions the variance of
  the slope along an axis is alpha^2 / 2 and the convolution adds variances, so alpha'^2 = alpha^2 + 2 Sigma. The value 2 Sigma
  is `SurfaceInteraction.leanAlphaX2` and `leanAlphaY2`.
* Applied by `conductor`, `multiscatterconductor` (and the other kinds of `MicrosurfaceMaterial`) and `thinfilm`.
* Only the diagonal of Sigma is used (the BSDF is axis aligned in the frame of the shading tangent): the covariance between the
  axes (grooves that run across the tangent) is left out.
* It does not combine with `"normalmapframework" "surfgrad"` or with a bump texture: the scene is rejected.

## LEADR: material `leadrconductor`

Parameters: `"string heightmap"`, `"float heightscale"` (length of the height 1; default 1), `roughness`, `uroughness`,
`vroughness` (default 0.05), `remaproughness`, and `eta` and `k`, or `reflectance`, as for `conductor`.

The pyramid holds the gradients of the height (central differences, per texture coordinate) and their moments. A lookup gives, in
the local frame (the gradient divided by |dpdu| and |dpdv|), the mean slope mu and the covariance Sigma of the footprint. The slopes
are a Gaussian (Beckmann) of mean mu and covariance Sigma + diag(alpha_x^2, alpha_y^2) / 2.

The BRDF is written against the macro surface, which the integrator's cosine is also of:

* D(wm) = P(s) / cos^4, normalised to the projected area of the macro surface (P the Gaussian, s the slope of wm);
* the area that a direction w sees: A(w) = mean over s of max(0, w.z - w.xy . s), a closed form (`phi(x) + x Phi(x)`);
* the mean surface is tilted by mu and shows c = w.z - w.xy . mu of the macro surface (the mesonormal of the paper). The Smith masking is
  G1 = c / A(w) (0 when c <= 0), the pair G2 = G1o G1i / (G1o + G1i - G1o G1i);
* f = F D(h) G2 / (4 wo.z wi.z), with the Fresnel of the conductor;
* the visible normals have the density max(0, wo . wm) D(wm) / A(wo). They are sampled in closed form: the slope along the
  direction that wo sees is a Gaussian weighted by the distance to the grazing angle (inverted by bisection of its integral), the
  slope across is a Gaussian.

The paper writes the BRDF against the mesonormal and corrects with the ratio of the cosines of the mesonormal and of the
macro normal. This is the same model without the correction, since the cosines are the macro ones throughout.

Limits: single scattering; the side of the macro surface the normal points to (a direction below it neither reflects nor is
reflected); the Gaussian slopes of the footprint (not the GGX tails); where the mean surface turns from the viewer
(c <= 0) the surface is hidden. A tilted mean surface has more area than the macro one and takes up to 1 / cos of the tilt
more light than the cosine of the macro surface says, so the albedo against the macro cosine can exceed 1: this is
the model, not an error.

## Tests

`lean_test.cs`: the pyramid keeps the spread of the striped normals (mean zero, covariance the square of the slope) and
reaches one texel for a size that is not a power of two; for no tilt the masking is the Beckmann one; the visible normals
integrate to 1 for centered and tilted distributions; the albedo by uniform directions equals the one by the sampled
directions, and the density and the value of a sampled direction equal PDF() and f().
